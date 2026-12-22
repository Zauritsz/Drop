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
        private System.Windows.Controls.ProgressBar? progressBar;
        private System.Windows.Controls.TextBlock? statusText;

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

            // Add progress bar and status text
            var progressPanel = new System.Windows.Controls.StackPanel
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 40)
            };
            System.Windows.Controls.Grid.SetRow(progressPanel, 2);

            progressBar = new System.Windows.Controls.ProgressBar
            {
                Width = 300,
                Height = 8,
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };

            statusText = new System.Windows.Controls.TextBlock
            {
                Foreground = new SolidColorBrush(Colors.White),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0),
                Visibility = Visibility.Collapsed
            };

            progressPanel.Children.Add(statusText);
            progressPanel.Children.Add(progressBar);
            mainGrid.Children.Add(progressPanel);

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
            transferService = new FileTransferService();
            
            transferService.DeviceFound += (sender, device) =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (!discoveredDevices.Any(d => d.IpAddress == device.IpAddress))
                    {
                        discoveredDevices.Add(device);
                        UpdateStatus($"Device discovered: {device.Name} ({device.IpAddress})");
                    }
                });
            };

            transferService.TransferProgress += (sender, progress) =>
            {
                Dispatcher.Invoke(() =>
                {
                    UpdateProgress(progress);
                });
            };

            transferService.FileReceived += (sender, metadata) =>
            {
                Dispatcher.Invoke(() =>
                {
                    UpdateStatus($"File received: {metadata.FileName}");
                });
            };

            // Start the transfer service
            _ = transferService.StartAsync();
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
                UpdateStatus($"Sending {newest.Name} to {target.Name}...");
                _ = transferService!.SendFileAsync(newest.FullName, target);
            }
            else
            {
                UpdateStatus($"Ready to send: {newest.Name}");
                MessageBox.Show($"Ready to send: {newest.Name}\n\n" +
                    "Your device is now discoverable as an iOS device.\n" +
                    "iOS devices can now see this PC in their sharing menu.",
                    "Drop");
            }
        }

        private void StopFileTransfer()
        {
            UpdateStatus("Transfer stopped");
            progressBar!.Visibility = Visibility.Collapsed;
        }

        private void UpdateStatus(string message)
        {
            if (statusText != null)
            {
                statusText.Text = message;
                statusText.Visibility = Visibility.Visible;
            }
        }

        private void UpdateProgress(TransferProgress progress)
        {
            if (progressBar != null && statusText != null)
            {
                if (progress.Status == TransferStatus.InProgress)
                {
                    progressBar.Visibility = Visibility.Visible;
                    progressBar.Maximum = progress.TotalBytes;
                    progressBar.Value = progress.TransferredBytes;
                    
                    var percentage = (progress.TransferredBytes * 100) / progress.TotalBytes;
                    statusText.Text = $"Transferring {progress.FileName}: {percentage:F1}%";
                    statusText.Visibility = Visibility.Visible;
                }
                else if (progress.Status == TransferStatus.Completed)
                {
                    statusText.Text = $"Completed: {progress.FileName}";
                    progressBar.Visibility = Visibility.Collapsed;
                }
                else if (progress.Status == TransferStatus.Failed)
                {
                    statusText.Text = $"Failed: {progress.FileName}";
                    progressBar.Visibility = Visibility.Collapsed;
                }
            }
        }
    }
}