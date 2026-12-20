using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AirdropClone.Shared
{
    /// <summary>
    /// Shared file transfer protocol for cross-platform device discovery and file transfer.
    /// UDP broadcast on port 8910 for discovery, TCP on port 8911 for file transfer.
    /// </summary>
    public class FileTransferService
    {
        public const int DiscoveryPort = 8910;
        public const int TransferPort = 8911;

        private UdpClient? udpClient;
        private TcpListener? tcpListener;
        private CancellationTokenSource? cancellationTokenSource;

        public event EventHandler<Device>? DeviceFound;
        public event EventHandler<TransferProgress>? TransferProgress;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = cancellationTokenSource.Token;

            _ = Task.Run(() => RunDiscoveryListenerAsync(token), token);
            _ = Task.Run(() => RunTransferListenerAsync(token), token);

            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            cancellationTokenSource?.Cancel();
            udpClient?.Dispose();
            tcpListener?.Stop();
            await Task.CompletedTask;
        }

        /// <summary>Send a file to a discovered device.</summary>
        public async Task SendFileAsync(string filePath, Device targetDevice, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("File not found", filePath);

            var fileInfo = new FileInfo(filePath);
            var metadata = new FileMetadata
            {
                FileName = fileInfo.Name,
                FileSize = fileInfo.Length,
                FileType = Path.GetExtension(fileInfo.Name),
                Timestamp = DateTime.Now
            };

            using var client = new TcpClient();
            await client.ConnectAsync(targetDevice.IpAddress, TransferPort, cancellationToken);

            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream);

            // Send metadata line, then raw file bytes
            await writer.WriteLineAsync(JsonSerializer.Serialize(metadata));
            await writer.FlushAsync();

            using var fileStream = File.OpenRead(filePath);
            await fileStream.CopyToAsync(stream, cancellationToken);

            TransferProgress?.Invoke(this, new TransferProgress
            {
                FileName = metadata.FileName,
                Progress = 1.0,
                Status = TransferStatus.Completed
            });
        }

        /// <summary>Broadcast a discovery request so nearby devices can see us.</summary>
        public async Task AnnounceAsync(string deviceName, CancellationToken cancellationToken = default)
        {
            udpClient ??= new UdpClient();
            var message = Encoding.UTF8.GetBytes($"DISCOVER:{deviceName}");
            await udpClient.SendAsync(message, message.Length,
                new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }

        private async Task RunDiscoveryListenerAsync(CancellationToken cancellationToken)
        {
            udpClient = new UdpClient(DiscoveryPort) { EnableBroadcast = true };

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var result = await udpClient.ReceiveAsync(cancellationToken);
                    var message = Encoding.UTF8.GetString(result.Buffer);

                    if (message.StartsWith("DISCOVER:"))
                    {
                        var device = new Device
                        {
                            Name = message.Substring(9),
                            IpAddress = result.RemoteEndPoint.Address.ToString(),
                            Type = DeviceType.Unknown,
                            IsAvailable = true
                        };

                        DeviceFound?.Invoke(this, device);

                        var response = Encoding.UTF8.GetBytes($"RESPONSE:{device.Name}");
                        await udpClient.SendAsync(response, response.Length, result.RemoteEndPoint);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Console.WriteLine($"Discovery error: {ex.Message}");
                }
            }
        }

        private async Task RunTransferListenerAsync(CancellationToken cancellationToken)
        {
            tcpListener = new TcpListener(IPAddress.Any, TransferPort);
            tcpListener.Start();

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var client = await tcpListener.AcceptTcpClientAsync(cancellationToken);
                    _ = Task.Run(() => HandleTransferClientAsync(client, cancellationToken), cancellationToken);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Console.WriteLine($"Transfer listener error: {ex.Message}");
                }
            }
        }

        private async Task HandleTransferClientAsync(TcpClient client, CancellationToken cancellationToken)
        {
            try
            {
                using (client)
                {
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream);

                    var metadataJson = await reader.ReadLineAsync(cancellationToken);
                    if (metadataJson == null) return;

                    var metadata = JsonSerializer.Deserialize<FileMetadata>(metadataJson);
                    if (metadata == null) return;

                    var receiveDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "AirdropClone");
                    Directory.CreateDirectory(receiveDir);
                    var filePath = Path.Combine(receiveDir, metadata.FileName);

                    using var fileStream = File.Create(filePath);
                    await stream.CopyToAsync(fileStream, cancellationToken);

                    TransferProgress?.Invoke(this, new TransferProgress
                    {
                        FileName = metadata.FileName,
                        Progress = 1.0,
                        Status = TransferStatus.Completed
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Console.WriteLine($"Transfer client error: {ex.Message}");
            }
        }
    }

    public class Device
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string IpAddress { get; set; } = string.Empty;
        public DeviceType Type { get; set; }
        public bool IsAvailable { get; set; }
    }

    public enum DeviceType
    {
        Unknown,
        Windows,
        iOS,
        Android,
        macOS,
        Linux
    }

    public class FileMetadata
    {
        public string FileName { get; set; } = string.Empty;
        public long FileSize { get; set; }
        public string FileType { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
    }

    public class TransferProgress
    {
        public string FileName { get; set; } = string.Empty;
        public double Progress { get; set; }
        public TransferStatus Status { get; set; }
    }

    public enum TransferStatus
    {
        Idle,
        Searching,
        Transferring,
        Completed,
        Failed
    }
}