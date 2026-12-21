using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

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

    public class FileTransferService
    {
        private UdpClient? udpClient;
        private bool isRunning;

        public event EventHandler<Device>? DeviceFound;
        public event EventHandler<TransferProgress>? TransferProgress;

        public List<Device> DiscoveredDevices { get; } = new();

        public async Task StartAsync()
        {
            if (isRunning) return;
            isRunning = true;

            try
            {
                udpClient = new UdpClient(8910);
                udpClient.EnableBroadcast = true;

                // Start listening for device announcements
                _ = Task.Run(ListenForDevices);

                // Start announcing ourselves
                _ = Task.Run(AnnounceSelf);
                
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

                // Connect to target device
                using var client = new TcpClient();
                await client.ConnectAsync(targetDevice.IpAddress, 8911);

                using var stream = client.GetStream();
                using var fileStream = fileInfo.OpenRead();

                // Send file header
                var header = JsonSerializer.Serialize(new
                {
                    FileName = fileInfo.Name,
                    FileSize = fileInfo.Length,
                    DeviceName = Environment.MachineName
                });

                var headerBytes = Encoding.UTF8.GetBytes(header);
                await stream.WriteAsync(headerBytes, 0, headerBytes.Length);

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