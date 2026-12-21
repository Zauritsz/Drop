using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Drop.Shared;

namespace Drop
{
    public partial class MainWindow : Window
    {
        private bool isTransferring = false;
        private FileTransferService? transferService;
        private System.Windows.Controls.Button? dropButton;
        private readonly List<Device> discoveredDevices = new();

        public MainWindow()
        {
            InitializeComponent();
            SetupEnhancedUI();
            InitializeTransferService();
        }

        private void SetupEnhancedUI()
        {
            // Enhanced UI with MAC spoofing support
            var darkBackground = new SolidColorBrush(Color.FromRgb(27, 39, 53));
            
            // Create main container
            var mainGrid = new System.Windows.Controls.Grid
            {
                Background = darkBackground
            };

            // Create star field background
            var starField = CreateStarField();
            System.Windows.Controls.Grid.SetRow(starField, 0);
            mainGrid.Children.Add(starField);

            // Create central content
            var contentGrid = new System.Windows.Controls.Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            System.Windows.Controls.Grid.SetRow(contentGrid, 1);

            // Create the Drop button with enhanced styling
            dropButton = new System.Windows.Controls.Button
            {
                Content = "Drop",
                FontSize = 36,
                FontWeight = FontWeights.Bold,
                Width = 220,
                Height = 220,
                Background = new SolidColorBrush(Color.FromRgb(79, 70, 229)),
                Foreground = new SolidColorBrush(Colors.White),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(124, 58, 237),
                    BlurRadius = 40,
                    ShadowDepth = 0,
                    Opacity = 0.6
                }
            };

            // Add hover effect
            dropButton.MouseEnter += (s, e) =>
            {
                dropButton.Background = new SolidColorBrush(Color.FromRgb(99, 102, 241));
                dropButton.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(124, 58, 237),
                    BlurRadius = 60,
                    ShadowDepth = 0,
                    Opacity = 0.8
                };
            };

            dropButton.MouseLeave += (s, e) =>
            {
                dropButton.Background = new SolidColorBrush(Color.FromRgb(79, 70, 229));
                dropButton.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(124, 58, 237),
                    BlurRadius = 40,
                    ShadowDepth = 0,
                    Opacity = 0.6
                };
            };

            dropButton.Click += DropButton_Click;
            contentGrid.Children.Add(dropButton);
            mainGrid.Children.Add(contentGrid);

            Content = mainGrid;
        }

        private System.Windows.Controls.Canvas CreateStarField()
        {
            var starField = new System.Windows.Controls.Canvas
            {
                Width = 800,
                Height = 600
            };

            var random = new Random();
            var starColors = new[]
            {
                Color.FromRgb(255, 255, 255),
                Color.FromRgb(226, 232, 240),
                Color.FromRgb(203, 213, 225)
            };

            // Create 100 stars with varying sizes and positions
            for (int i = 0; i < 100; i++)
            {
                var star = new System.Windows.Shapes.Ellipse
                {
                    Width = random.Next(1, 4),
                    Height = random.Next(1, 4),
                    Fill = new SolidColorBrush(starColors[random.Next(starColors.Length)]),
                    Opacity = random.NextDouble() * 0.8 + 0.2
                };

                System.Windows.Controls.Canvas.SetLeft(star, random.Next(0, 800));
                System.Windows.Controls.Canvas.SetTop(star, random.Next(0, 600));
                starField.Children.Add(star);
            }

            return starField;
        }

        private void InitializeTransferService()
        {
            // Use Apple device spoofing for iOS detection
            var appleSpoofer = new AppleDeviceSpoofer(Environment.MachineName);
            appleSpoofer.DeviceDetected += (sender, device) =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (!discoveredDevices.Any(d => d.IpAddress == device.IpAddress))
                    {
                        discoveredDevices.Add(device);
                        Console.WriteLine($"Apple device detected: {device.Name} ({device.IpAddress}) - Type: {device.Type}");
                    }
                });
            };

            // Start the Apple device spoofing service
            _ = appleSpoofer.StartAsync();
        }

        private void DropButton_Click(object sender, RoutedEventArgs e)
        {
            isTransferring = !isTransferring;

            if (dropButton != null)
            {
                dropButton.Background = new SolidColorBrush(
                    isTransferring ? 
                    Color.FromRgb(59, 130, 246) : 
                    Color.FromRgb(79, 70, 229)
                );
            }

            if (isTransferring)
            {
                StartFileTransfer();
            }
            else
            {
                StopFileTransfer();
            }
        }

        private void StartFileTransfer()
        {
            // Prototype: pick the most recently modified file in the user's Documents
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var newest = new DirectoryInfo(documents)
                .GetFiles()
                .OrderByDescending(f => f.LastWriteTime)
                .FirstOrDefault();

            if (newest == null)
            {
                MessageBox.Show("No files found to transfer.", "Drop");
                return;
            }

            // Announce ourselves as an iOS device so iOS devices can discover us
            _ = transferService?.AnnounceAsync(Environment.MachineName);

            // If we have discovered devices, send to the first one
            if (discoveredDevices.Count > 0)
            {
                var target = discoveredDevices[0];
                _ = transferService!.SendFileAsync(newest.FullName, target);
            }
            else
            {
                MessageBox.Show($"Ready to send: {newest.Name}\n\n" +
                    "Your device is now discoverable as an iOS device.\n" +
                    "iOS devices can now see this PC in their sharing menu.",
                    "Drop");
            }
        }

        private void StopFileTransfer()
        {
            // Placeholder for stop logic
        }

        private void TransferService_DeviceFound(object? sender, Device device)
        {
            Dispatcher.Invoke(() =>
            {
                if (!discoveredDevices.Any(d => d.IpAddress == device.IpAddress))
                {
                    discoveredDevices.Add(device);
                    Console.WriteLine($"Device found: {device.Name} ({device.IpAddress}) - Type: {device.Type}");
                }
            });
        }

        private void TransferService_TransferProgress(object? sender, TransferProgress progress)
        {
            Dispatcher.Invoke(() =>
            {
                Console.WriteLine($"Transfer: {progress.FileName} - {progress.Status}");
            });
        }
    }
}