using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace Drop.Shared
{
    public class Device
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = "";
        public string IpAddress { get; set; } = "";
        public string MacAddress { get; set; } = "";
        public DeviceType Type { get; set; } = DeviceType.Unknown;
        public DateTime LastSeen { get; set; } = DateTime.UtcNow;

        public enum DeviceType
        {
            Unknown,
            Windows,
            iOS,
            Android,
            macOS,
            Linux
        }
    }

    public enum TransferStatus
    {
        Pending,
        InProgress,
        Completed,
        Failed
    }

    public class TransferProgress
    {
        public string FileName { get; set; } = "";
        public long TotalBytes { get; set; }
        public long TransferredBytes { get; set; }
        public TransferStatus Status { get; set; } = TransferStatus.Pending;
    }

    public class FileMetadata
    {
        public string FileName { get; set; } = "";
        public long FileSize { get; set; }
        public string FileType { get; set; } = "";
        public DateTime Timestamp { get; set; }
        public string DeviceName { get; set; } = "";
        public string Checksum { get; set; } = "";
    }

    public class FileTransferService
    {
        private UdpClient? udpClient;
        private TcpListener? tcpListener;
        private bool isRunning;
        private readonly string receiveDirectory;

        public event EventHandler<Device>? DeviceFound;
        public event EventHandler<TransferProgress>? TransferProgress;
        public event EventHandler<FileMetadata>? FileReceived;

        public List<Device> DiscoveredDevices { get; } = new();

        public FileTransferService(string? receiveDir = null)
        {
            receiveDirectory = receiveDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Drop"
            );
            
            // Ensure receive directory exists
            Directory.CreateDirectory(receiveDirectory);
        }

        public async Task StartAsync()
        {
            if (isRunning) return;
            isRunning = true;

            try
            {
                // Start UDP discovery listener
                udpClient = new UdpClient(8910);
                udpClient.EnableBroadcast = true;
                _ = Task.Run(ListenForDevices);
                _ = Task.Run(AnnounceSelf);

                // Start TCP file receiver
                tcpListener = new TcpListener(System.Net.IPAddress.Any, 8911);
                tcpListener.Start();
                _ = Task.Run(ListenForFiles);
                
                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to start FileTransferService: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            isRunning = false;
            udpClient?.Close();
            udpClient = null;
            tcpListener?.Stop();
            tcpListener = null;
            await Task.CompletedTask;
        }

        private async Task ListenForDevices()
        {
            while (isRunning && udpClient != null)
            {
                try
                {
                    var result = await udpClient.ReceiveAsync();
                    var message = Encoding.UTF8.GetString(result.Buffer);

                    if (message.StartsWith("DROP:"))
                    {
                        var parts = message.Split(':');
                        if (parts.Length >= 4)
                        {
                            var device = new Device
                            {
                                Name = parts[1],
                                IpAddress = result.RemoteEndPoint.Address.ToString(),
                                MacAddress = parts[2],
                                Type = ParseDeviceType(parts[3])
                            };

                            // Check if we already know this device
                            var existing = DiscoveredDevices.FirstOrDefault(d => d.IpAddress == device.IpAddress);
                            if (existing != null)
                            {
                                existing.LastSeen = DateTime.UtcNow;
                            }
                            else
                            {
                                DiscoveredDevices.Add(device);
                                DeviceFound?.Invoke(this, device);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error listening for devices: {ex.Message}");
                }
            }
        }

        private async Task ListenForFiles()
        {
            while (isRunning && tcpListener != null)
            {
                try
                {
                    var client = await tcpListener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleIncomingFile(client));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error accepting file connection: {ex.Message}");
                }
            }
        }

        private async Task HandleIncomingFile(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                {
                    // Read metadata line
                    var metadataBuffer = new byte[4096];
                    int bytesRead = await stream.ReadAsync(metadataBuffer, 0, metadataBuffer.Length);
                    var metadataJson = Encoding.UTF8.GetString(metadataBuffer, 0, bytesRead);
                    
                    // Parse metadata (assuming it's null-terminated or we read until we have valid JSON)
                    var metadata = JsonSerializer.Deserialize<FileMetadata>(metadataJson.TrimEnd('\0'));
                    
                    if (metadata == null)
                    {
                        Console.WriteLine("Failed to parse file metadata");
                        return;
                    }

                    // Generate unique filename if needed
                    var fileName = metadata.FileName;
                    var savePath = Path.Combine(receiveDirectory, fileName);
                    var counter = 1;
                    var baseName = Path.GetFileNameWithoutExtension(fileName);
                    var extension = Path.GetExtension(fileName);
                    
                    while (File.Exists(savePath))
                    {
                        fileName = $"{baseName}_{counter}{extension}";
                        savePath = Path.Combine(receiveDirectory, fileName);
                        counter++;
                    }

                    // Receive file data
                    using (var fileStream = new FileStream(savePath, FileMode.Create, FileAccess.Write))
                    {
                        var buffer = new byte[8192];
                        long totalBytesReceived = 0;
                        
                        while (totalBytesReceived < metadata.FileSize)
                        {
                            bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                            if (bytesRead == 0) break;
                            
                            await fileStream.WriteAsync(buffer, 0, bytesRead);
                            totalBytesReceived += bytesRead;
                            
                            // Report progress
                            var progress = new TransferProgress
                            {
                                FileName = fileName,
                                TotalBytes = metadata.FileSize,
                                TransferredBytes = totalBytesReceived,
                                Status = TransferStatus.InProgress
                            };
                            OnTransferProgress(progress);
                        }

                        // Verify checksum if provided
                        if (!string.IsNullOrEmpty(metadata.Checksum))
                        {
                            var checksum = CalculateFileChecksum(savePath);
                            if (checksum != metadata.Checksum)
                            {
                                Console.WriteLine($"Checksum mismatch for {fileName}");
                                File.Delete(savePath);
                                return;
                            }
                        }

                        // Report completion
                        var completedProgress = new TransferProgress
                        {
                            FileName = fileName,
                            TotalBytes = metadata.FileSize,
                            TransferredBytes = metadata.FileSize,
                            Status = TransferStatus.Completed
                        };
                        OnTransferProgress(completedProgress);

                        // Notify file received
                        metadata.FileName = fileName;
                        FileReceived?.Invoke(this, metadata);
                        
                        Console.WriteLine($"File received: {fileName} ({metadata.FileSize} bytes)");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling incoming file: {ex.Message}");
                OnTransferProgress(new TransferProgress
                {
                    FileName = "Unknown",
                    Status = TransferStatus.Failed
                });
            }
        }

        private async Task AnnounceSelf()
        {
            var macAddress = GetSpoofedMacAddress();
            var deviceType = "iOS"; // Spoof as iOS device
            var deviceName = Environment.MachineName;

            var announcement = $"DROP:{deviceName}:{macAddress}:{deviceType}";
            var data = Encoding.UTF8.GetBytes(announcement);

            while (isRunning)
            {
                try
                {
                    await udpClient?.SendAsync(data, data.Length, new System.Net.IPEndPoint(System.Net.IPAddress.Broadcast, 8910));
                    await Task.Delay(5000); // Announce every 5 seconds
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error announcing self: {ex.Message}");
                }
            }
        }

        private string GetSpoofedMacAddress()
        {
            // Generate a MAC address that looks like an Apple device
            // Apple MAC addresses typically start with specific prefixes
            var random = new Random();
            var applePrefixes = new[] { "00:03:93", "00:05:02", "00:0A:27", "00:0D:93", "00:11:24", "00:14:51", "00:16:CB", "00:17:F2", "00:1B:63", "00:1D:4F" };

            var prefix = applePrefixes[random.Next(applePrefixes.Length)];
            var suffix = $"{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}";

            return $"{prefix}:{suffix}";
        }

        private Device.DeviceType ParseDeviceType(string typeString)
        {
            return typeString.ToLower() switch
            {
                "windows" => Device.DeviceType.Windows,
                "ios" => Device.DeviceType.iOS,
                "android" => Device.DeviceType.Android,
                "macos" => Device.DeviceType.macOS,
                "linux" => Device.DeviceType.Linux,
                _ => Device.DeviceType.Unknown
            };
        }

        public async Task SendFileAsync(string filePath, Device targetDevice)
        {
            try
            {
                var fileInfo = new FileInfo(filePath);
                var progress = new TransferProgress
                {
                    FileName = fileInfo.Name,
                    TotalBytes = fileInfo.Length,
                    Status = TransferStatus.InProgress
                };

                // Calculate checksum
                var checksum = CalculateFileChecksum(filePath);

                // Create metadata
                var metadata = new FileMetadata
                {
                    FileName = fileInfo.Name,
                    FileSize = fileInfo.Length,
                    FileType = fileInfo.Extension,
                    Timestamp = DateTime.UtcNow,
                    DeviceName = Environment.MachineName,
                    Checksum = checksum
                };

                // Connect to target device
                using var client = new TcpClient();
                await client.ConnectAsync(targetDevice.IpAddress, 8911);

                using var stream = client.GetStream();
                using var fileStream = fileInfo.OpenRead();

                // Send metadata as JSON line
                var metadataJson = JsonSerializer.Serialize(metadata);
                var metadataBytes = Encoding.UTF8.GetBytes(metadataJson + "\n");
                await stream.WriteAsync(metadataBytes, 0, metadataBytes.Length);

                // Send file data
                var buffer = new byte[8192];
                int bytesRead;
                long totalBytesRead = 0;

                while ((bytesRead = await fileStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await stream.WriteAsync(buffer, 0, bytesRead);
                    totalBytesRead += bytesRead;
                    progress.TransferredBytes = totalBytesRead;
                    OnTransferProgress(progress);
                }

                progress.Status = TransferStatus.Completed;
                OnTransferProgress(progress);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending file: {ex.Message}");
                OnTransferProgress(new TransferProgress
                {
                    FileName = Path.GetFileName(filePath),
                    Status = TransferStatus.Failed
                });
            }
        }

        private string CalculateFileChecksum(string filePath)
        {
            using var sha256 = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            var hash = sha256.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        protected virtual void OnTransferProgress(TransferProgress progress)
        {
            TransferProgress?.Invoke(this, progress);
        }

        public async Task AnnounceAsync(string deviceName)
        {
            var macAddress = GetSpoofedMacAddress();
            var deviceType = "iOS"; // Spoof as iOS device
            var announcement = $"DROP:{deviceName}:{macAddress}:{deviceType}";
            var data = Encoding.UTF8.GetBytes(announcement);

            try
            {
                await udpClient?.SendAsync(data, data.Length, new System.Net.IPEndPoint(System.Net.IPAddress.Broadcast, 8910));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error announcing: {ex.Message}");
            }
        }
    }
}