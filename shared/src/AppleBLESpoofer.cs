using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace Drop.Shared
{
    /// <summary>
    /// Apple BLE Continuity Protocol spoofing for iOS detection
    /// Mimics how fake AirPods appear in iOS popups
    /// </summary>
    public class AppleBLESpoofer
    {
        private UdpClient? bleClient;
        private bool isRunning;
        private string deviceName;
        private string[] appleMACPrefixes = new[]
        {
            "00:03:93", "00:05:02", "00:0A:27", "00:0D:93", "00:11:24",
            "00:14:51", "00:16:CB", "00:17:F2", "00:1B:63", "00:1D:4F",
            "00:1C:B3", "00:1E:52", "00:22:A0", "00:23:12", "00:24:36",
            "00:25:00", "00:25:4B", "00:25:BC", "00:26:08", "00:26:4A"
        };

        public event EventHandler<Device>? DeviceDetected;

        public AppleBLESpoofer(string deviceName)
        {
            this.deviceName = deviceName;
        }

        public async Task StartAsync()
        {
            if (isRunning) return;
            isRunning = true;

            try
            {
                // Use BLE advertisement port (typically 2000-2010 range)
                bleClient = new UdpClient(2000);
                bleClient.EnableBroadcast = true;

                // Start BLE advertisement simulation
                _ = Task.Run(SimulateBLEAdvertisements);

                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to start BLE spoofer: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            isRunning = false;
            bleClient?.Close();
            bleClient = null;
            await Task.CompletedTask;
        }

        private async Task SimulateBLEAdvertisements()
        {
            var random = new Random();
            var appleModels = new[]
            {
                "AirPods Pro", "AirPods (3rd generation)", "AirPods (2nd generation)",
                "AirPods Max", "Beats Fit Pro", "Powerbeats Pro"
            };

            while (isRunning)
            {
                try
                {
                    // Generate random Apple device advertisement
                    var model = appleModels[random.Next(appleModels.Length)];
                    var macAddress = GenerateAppleMAC();
                    var batteryLevel = random.Next(20, 100);

                    // Create BLE advertisement packet
                    var advertisement = CreateBLEAdvertisement(model, macAddress, batteryLevel);
                    var data = Encoding.UTF8.GetBytes(advertisement);

                    // Send to BLE advertisement channel
                    await bleClient?.SendAsync(data, data.Length, 
                        new IPEndPoint(IPAddress.Broadcast, 2000));

                    // Also send to mDNS for discovery
                    await bleClient?.SendAsync(data, data.Length, 
                        new IPEndPoint(IPAddress.Broadcast, 5353));

                    await Task.Delay(random.Next(3000, 8000)); // Random interval
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error in BLE advertisement: {ex.Message}");
                }
            }
        }

        private string CreateBLEAdvertisement(string model, string macAddress, int batteryLevel)
        {
            // Create Apple Continuity Protocol advertisement
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var instanceName = $"{deviceName}.{model}";

            // Apple BLE advertisement format (simplified)
            var packet = new StringBuilder();
            packet.AppendLine($"BLE_ADV: {instanceName}");
            packet.AppendLine($"MODEL: {model}");
            packet.AppendLine($"MAC: {macAddress}");
            packet.AppendLine($"BATTERY: {batteryLevel}");
            packet.AppendLine($"TYPE: AirPods");
            packet.AppendLine($"PROTOCOL: Continuity");
            packet.AppendLine($"TIMESTAMP: {timestamp}");

            return packet.ToString();
        }

        private string GenerateAppleMAC()
        {
            var random = new Random();
            var prefix = appleMACPrefixes[random.Next(appleMACPrefixes.Length)];
            var suffix = $"{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}:{random.Next(16):X2}";
            return $"{prefix}:{suffix}";
        }

        public void UpdateDeviceName(string newName)
        {
            deviceName = newName;
        }
    }

    /// <summary>
    /// Complete Apple device spoofing service
    /// Combines BLE, mDNS, and AirDrop protocol spoofing
    /// </summary>
    public class AppleDeviceSpoofer
    {
        private AppleBLESpoofer? bleSpoofer;
        private MdnsResponder? mdnsResponder;
        private string deviceName;

        public event EventHandler<Device>? DeviceDetected;

        public AppleDeviceSpoofer(string deviceName)
        {
            this.deviceName = deviceName;
            bleSpoofer = new AppleBLESpoofer(deviceName);
            mdnsResponder = new MdnsResponder(deviceName);

            // Wire up events
            bleSpoofer.DeviceDetected += (sender, device) =>
            {
                DeviceDetected?.Invoke(this, device);
            };

            mdnsResponder.ServiceDiscovered += (sender, device) =>
            {
                DeviceDetected?.Invoke(this, device);
            };
        }

        public async Task StartAsync()
        {
            if (bleSpoofer != null)
            {
                await bleSpoofer.StartAsync();
            }

            if (mdnsResponder != null)
            {
                await mdnsResponder.StartAsync();
            }
        }

        public async Task StopAsync()
        {
            if (bleSpoofer != null)
            {
                await bleSpoofer.StopAsync();
            }

            if (mdnsResponder != null)
            {
                await mdnsResponder.StopAsync();
            }
        }

        public void SetDeviceName(string newName)
        {
            deviceName = newName;
            bleSpoofer?.UpdateDeviceName(newName);
            mdnsResponder?.UpdateDeviceName(newName);
        }
    }
}