import SwiftUI

struct ContentView: View {
    @StateObject private var transferService = FileTransferService()
    @State private var isTransferring = false
    @State private var selectedFile: URL?
    
    var body: some View {
        VStack(spacing: 20) {
            Spacer()
            
            // Big Drop button
            Button(action: {
                handleDropAction()
            }) {
                VStack {
                    Text("Drop")
                        .font(.system(size: 32, weight: .bold))
                    Text(isTransferring ? "Transferring..." : "Tap to transfer")
                        .font(.caption)
                }
                .foregroundColor(.white)
                .frame(width: 200, height: 200)
                .background(
                    Circle()
                        .fill(isTransferring ? Color.blue : Color.indigo)
                )
                .shadow(radius: 10)
            }
            
            // File picker
            FilePicker(selectedFile: $selectedFile)
            
            Spacer()
        }
        .padding()
        .onAppear {
            transferService.start()
        }
        .onDisappear {
            transferService.stop()
        }
    }
    
    private func handleDropAction() {
        isTransferring.toggle()
        
        if isTransferring {
            // Start file transfer
            startFileTransfer()
        } else {
            // Stop file transfer
            stopFileTransfer()
        }
    }
    
    private func startFileTransfer() {
        guard let file = selectedFile else {
            print("No file selected")
            return
        }
        
        // Announce ourselves so nearby devices can discover us
        transferService.announce(deviceName: UIDevice.current.name)
        
        // If we have discovered devices, send to the first one
        if let target = transferService.discoveredDevices.first {
            transferService.sendFile(file, to: target)
        } else {
            print("No devices discovered yet. Make sure other devices are on the same network.")
        }
    }
    
    private func stopFileTransfer() {
        // TODO: Implement stop transfer logic
        print("Stopping transfer")
    }
}

struct FilePicker: View {
    @Binding var selectedFile: URL?
    
    var body: some View {
        VStack {
            Text("Selected file:")
                .font(.headline)
            
            Text(selectedFile?.lastPathComponent ?? "No file selected")
                .font(.body)
                .foregroundColor(.secondary)
            
            Button("Choose File") {
                // TODO: Implement file picker
                print("File picker would open here")
            }
            .padding(.vertical, 8)
        }
    }
}

struct ContentView_Previews: PreviewProvider {
    static var previews: some View {
        ContentView()
    }
}
        .padding()
    }
    
    private func handleDropAction() {
        isTransferring.toggle()
        
        if isTransferring {
            // Start file transfer
            startFileTransfer()
        } else {
            // Stop file transfer
            stopFileTransfer()
        }
    }
    
    private func startFileTransfer() {
        guard let file = selectedFile else {
            print("No file selected")
            return
        }
        
        // TODO: Implement actual file transfer logic
        print("Starting transfer for: \(file.lastPathComponent)")
    }
    
    private func stopFileTransfer() {
        // TODO: Implement stop transfer logic
        print("Stopping transfer")
    }
}

struct FilePicker: View {
    @Binding var selectedFile: URL?
    
    var body: some View {
        VStack {
            Text("Selected file:")
                .font(.headline)
            
            Text(selectedFile?.lastPathComponent ?? "No file selected")
                .font(.body)
                .foregroundColor(.secondary)
            
            Button("Choose File") {
                // TODO: Implement file picker
                print("File picker would open here")
            }
            .padding(.vertical, 8)
        }
    }
}

struct ContentView_Previews: PreviewProvider {
    static var previews: some View {
        ContentView()
    }
}