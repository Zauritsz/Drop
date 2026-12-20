using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AirdropClone.Shared;

namespace AirdropClone
{
    public partial class MainWindow : Window
    {
        private bool isTransferring = false;
        private FileTransferService? transferService;
        private System.Windows.Controls.Button? dropButton;

        public MainWindow()
        {
            InitializeComponent();
            SetupUI();
            InitializeTransferService();
        }

        private void SetupUI()
        {
            dropButton = new System.Windows.Controls.Button
            {
                Content = "Drop",
                FontSize = 32,
                FontWeight = FontWeights.Bold,
                Width = 200,
                Height = 200,
                Background = new SolidColorBrush(Colors.Indigo),
                Foreground = new SolidColorBrush(Colors.White),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            dropButton.Click += DropButton_Click;
            Content = dropButton;
        }

        private void InitializeTransferService()
        {
            transferService = new FileTransferService();
            transferService.DeviceFound += TransferService_DeviceFound;
            transferService.TransferProgress += TransferService_TransferProgress;

            _ = transferService.StartAsync();
        }

        private void DropButton_Click(object sender, RoutedEventArgs e)
        {
            isTransferring = !isTransferring;

            if (dropButton != null)
            {
                dropButton.Background = new SolidColorBrush(
                    isTransferring ? Colors.Blue : Colors.Indigo);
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
                MessageBox.Show("No files found to transfer.", "AirDrop Clone");
                return;
            }

            // Prototype: announce ourselves so nearby devices can discover us
            _ = transferService?.AnnounceAsync(Environment.MachineName);

            MessageBox.Show($"Ready to send: {newest.Name}\n\n" +
                "Full peer-to-peer transfer UI coming in the next iteration.",
                "AirDrop Clone");
        }

        private void StopFileTransfer()
        {
            // Placeholder for stop logic
        }

        private void TransferService_DeviceFound(object? sender, Device device)
        {
            Dispatcher.Invoke(() =>
            {
                Console.WriteLine($"Device found: {device.Name} ({device.IpAddress})");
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