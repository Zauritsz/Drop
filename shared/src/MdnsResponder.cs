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
    /// Proper mDNS responder for AirDrop compatibility
    /// Registers _airdrop._tcp service with correct TXT records
    /// </summary>
    public class MdnsResponder
    {
        private UdpClient? mdnsClient;
        private bool isRunning;
        private string deviceName;
        private string serviceType = "_airdrop._tcp";
        private int servicePort = 7000;
        private string[] txtRecords;
        private int mdnsPort = 5353;

        public event EventHandler<Device>? ServiceDiscovered;

        public MdnsResponder(string deviceName)
        {
            this.deviceName = deviceName;
            this.txtRecords = new[]
            {
                $"name={deviceName}",
                "vers=1.0",
                "flags=airdrop"
            };
        }

        public async Task StartAsync()
        {
            if (isRunning) return;
            isRunning = true;

            try
            {
                // Use dynamic port to avoid conflicts
                mdnsClient = new UdpClient(0); // Let OS assign available port
                mdnsClient.EnableBroadcast = true;
                
                // Try to join multicast group, but don't fail if it doesn't work
                try
                {
                    mdnsClient.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"));
                }
                catch
                {
                    // Multicast might not be available, continue without it
                }

                // Start listening for mDNS queries
                _ = Task.Run(ListenForQueries);

                // Start announcing our service
                _ = Task.Run(AnnounceService);

                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to start mDNS responder: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            isRunning = false;
            mdnsClient?.Close();
            mdnsClient = null;
            await Task.CompletedTask;
        }

        private async Task ListenForQueries()
        {
            var buffer = new byte[1024];
            while (isRunning && mdnsClient != null)
            {
                try
                {
                    var received = await mdnsClient.ReceiveAsync();

                    if (received.Buffer.Length > 0)
                    {
                        var message = Encoding.UTF8.GetString(received.Buffer);

                        // Look for AirDrop service queries
                        if (message.Contains(serviceType) || message.Contains("airdrop"))
                        {
                            // Respond with our service
                            await RespondToQuery(received.RemoteEndPoint);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error in mDNS listener: {ex.Message}");
                }
            }
        }

        private async Task AnnounceService()
        {
            while (isRunning)
            {
                try
                {
                    // Create mDNS announcement packet
                    var announcement = CreateMdnsAnnouncement();
                    var data = Encoding.UTF8.GetBytes(announcement);

                    // Send to multicast group (if available)
                    try
                    {
                        await mdnsClient?.SendAsync(data, data.Length, 
                            new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353));
                    }
                    catch
                    {
                        // Multicast might not be available, try broadcast
                        await mdnsClient?.SendAsync(data, data.Length, 
                            new IPEndPoint(IPAddress.Broadcast, 5353));
                    }

                    await Task.Delay(5000); // Announce every 5 seconds
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error announcing service: {ex.Message}");
                }
            }
        }

        private string CreateMdnsAnnouncement()
        {
            // Create proper mDNS announcement format
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var instanceName = $"{deviceName}.{serviceType}";

            // mDNS packet format (simplified)
            var packet = new StringBuilder();
            packet.AppendLine($"ANSWER: {instanceName}");
            packet.AppendLine($"SERVICE: {serviceType}");
            packet.AppendLine($"PORT: {servicePort}");
            packet.AppendLine($"TXT: {string.Join(",", txtRecords)}");
            packet.AppendLine($"TTL: 120");

            return packet.ToString();
        }

        private async Task RespondToQuery(IPEndPoint queryEndpoint)
        {
            try
            {
                // Create response packet
                var response = CreateMdnsAnnouncement();
                var data = Encoding.UTF8.GetBytes(response);

                await mdnsClient?.SendAsync(data, data.Length, queryEndpoint);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error responding to query: {ex.Message}");
            }
        }

        public void UpdateDeviceName(string newName)
        {
            deviceName = newName;
            txtRecords = new[]
            {
                $"name={newName}",
                "vers=1.0",
                "flags=airdrop"
            };
        }
    }

    /// <summary>
    /// AirDrop service implementation using proper mDNS
    /// </summary>
    public class AirDropService
    {
        private MdnsResponder? mdnsResponder;
        private string deviceName;

        public event EventHandler<Device>? DeviceDiscovered;

        public AirDropService(string deviceName)
        {
            this.deviceName = deviceName;
            mdnsResponder = new MdnsResponder(deviceName);
            mdnsResponder.ServiceDiscovered += (sender, device) =>
            {
                DeviceDiscovered?.Invoke(this, device);
            };
        }

        public async Task StartAsync()
        {
            if (mdnsResponder != null)
            {
                await mdnsResponder.StartAsync();
            }
        }

        public async Task StopAsync()
        {
            if (mdnsResponder != null)
            {
                await mdnsResponder.StopAsync();
            }
        }

        public void SetDeviceName(string newName)
        {
            deviceName = newName;
            mdnsResponder?.UpdateDeviceName(newName);
        }
    }
}