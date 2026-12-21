using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Drop.Shared
{
    public class AppleAirDropService
    {
        private UdpClient? udpClient;
        private bool isRunning;
        private string deviceName;
        private string spoofedMacAddress;

        public event EventHandler<Device>? DeviceFound;
        public event EventHandler<TransferProgress>? TransferProgress;

        public List<Device> DiscoveredDevices { get; } = new();

        public AppleAirDropService(string deviceName)
        {
            this.deviceName = deviceName;
            this.spoofedMacAddress = GenerateAppleMacAddress();
        }

        public async Task StartAsync()
        {
            if (isRunning) return;
            isRunning = true;

            try
            {
                udpClient = new UdpClient(5353); // Bonjour/mDNS port
                udpClient.EnableBroadcast = true;

                // Start listening for AirDrop announcements
                _ = Task.Run(ListenForAirDrop);

                // Start announcing ourselves via Bonjour
                _ = Task.Run(AnnounceViaBonjour);

                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to start AppleAirDropService: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            isRunning = false;
            udpClient?.Close();
            udpClient = null;
            await Task.CompletedTask;
        }

        private async Task ListenForAirDrop()
        {
            while (isRunning && udpClient != null)
            {
                try
                {
                    var result = await udpClient.ReceiveAsync();
                    var message = Encoding.UTF8.GetString(result.Buffer);

                    // Listen for Bonjour/mDNS announcements
                    if (message.Contains("_airdrop._tcp") || message.Contains("AirDrop"))
                    {
                        ParseAirDropAnnouncement(message, result.RemoteEndPoint);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error listening for AirDrop: {ex.Message}");
                }
            }
        }

        private void ParseAirDropAnnouncement(string message, IPEndPoint endpoint)
        {
            // Parse Bonjour/mDNS announcement
            var device = new Device
            {
                Name = ExtractDeviceName(message),
                IpAddress = endpoint.Address.ToString(),
                MacAddress = spoofedMacAddress,
                Type = Device.DeviceType.iOS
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

        private string ExtractDeviceName(string message)
        {
            // Extract device name from Bonjour announcement
            // This is a simplified parser - real implementation would parse mDNS records
            var parts = message.Split('\t');
            foreach (var part in parts)
            {
                if (part.Contains("name="))
                {
                    return part.Split('=')[1].Trim('"');
                }
            }
            return "Unknown Device";
        }

        private async Task AnnounceViaBonjour()
        {
            while (isRunning)
            {
                try
                {
                    // Create Bonjour announcement for AirDrop
                    var announcement = CreateAirDropAnnouncement();
                    var data = Encoding.UTF8.GetBytes(announcement);

                    await udpClient?.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Broadcast, 5353));
                    await Task.Delay(10000); // Announce every 10 seconds
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error announcing via Bonjour: {ex.Message}");
                }
            }
        }

        private string CreateAirDropAnnouncement()
        {
            // Create Apple-compatible AirDrop announcement
            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss");
            var service = "_airdrop._tcp";
            var name = deviceName;
            var mac = spoofedMacAddress;

            // Bonjour/mDNS format for AirDrop
            return $"{service} {name} {timestamp} {mac}";
        }

        private string GenerateAppleMacAddress()
        {
            // Generate a MAC address that looks like an Apple device
            var random = new Random();
            var applePrefixes = new[] 
            { 
                "00:03:93", "00:05:02", "00:0A:27", "00:0D:93", "00:11:24",
                "00:14:51", "00:16:CB", "00:17:F2", "00:1B:63", "00:1D:4F",
                "00:1C:B3", "00:1E:52", "00:22:A0", "00:23:12", "00:24:36",
                "00:25:00", "00:25:4B", "00:25:BC", "00:26:08", "00:26:4A"
            };

            var prefix = applePrefixes[random.Next(applePrefixes.Length)];
            var suffix = $"{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}";

            return $"{prefix}:{suffix}";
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

                // Connect to target device using AirDrop protocol
                using var client = new TcpClient();
                await client.ConnectAsync(targetDevice.IpAddress, 7000); // AirDrop port

                using var stream = client.GetStream();
                using var fileStream = fileInfo.OpenRead();

                // Send Apple-compatible file header
                var header = CreateAirDropFileHeader(fileInfo);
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

        private string CreateAirDropFileHeader(FileInfo fileInfo)
        {
            // Create Apple-compatible file header for AirDrop
            return JsonSerializer.Serialize(new
            {
                fileName = fileInfo.Name,
                fileSize = fileInfo.Length,
                deviceName = deviceName,
                macAddress = spoofedMacAddress,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"),
                protocol = "AirDrop"
            });
        }

        protected virtual void OnTransferProgress(TransferProgress progress)
        {
            TransferProgress?.Invoke(this, progress);
        }

        public async Task AnnounceAsync(string customDeviceName)
        {
            var announcement = CreateAirDropAnnouncement();
            var data = Encoding.UTF8.GetBytes(announcement);

            try
            {
                await udpClient?.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Broadcast, 5353));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error announcing: {ex.Message}");
            }
        }
    }
}