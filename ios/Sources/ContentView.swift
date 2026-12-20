import SwiftUI

struct ContentView: View {
    @StateObject private var transferService = FileTransferService()
    @State private var isTransferring = false
    @State private var selectedFile: URL?
    
    var body: some View {
        ZStack {
            // Dark star background
            DarkStarBackground()
            
            VStack(spacing: 20) {
                Spacer()
                
                // Big Drop button with dark star styling
                Button(action: {
                    handleDropAction()
                }) {
                    VStack {
                        Text("Drop")
                            .font(.system(size: 36, weight: .bold))
                        Text(isTransferring ? "Transferring..." : "Tap to transfer")
                            .font(.caption)
                            .opacity(0.8)
                    }
                    .foregroundColor(.white)
                    .frame(width: 220, height: 220)
                    .background(
                        Circle()
                            .fill(
                                LinearGradient(
                                    gradient: Gradient(colors: [
                                        Color(red: 0.31, green: 0.27, blue: 0.9),
                                        Color(red: 0.49, green: 0.23, blue: 0.93),
                                        Color(red: 0.66, green: 0.33, blue: 0.97)
                                    ]),
                                    startPoint: .topLeading,
                                    endPoint: .bottomTrailing
                                )
                            )
                    )
                    .shadow(color: Color(red: 0.49, green: 0.23, blue: 0.93).opacity(0.6), radius: 20, x: 0, y: 0)
                    .shadow(color: Color(red: 0.49, green: 0.23, blue: 0.93).opacity(0.3), radius: 40, x: 0, y: 0)
                }
                
                // File picker
                FilePicker(selectedFile: $selectedFile)
                
                Spacer()
            }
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

struct DarkStarBackground: View {
    var body: some View {
        ZStack {
            // Dark gradient background
            LinearGradient(
                gradient: Gradient(colors: [
                    Color(red: 0.11, green: 0.15, blue: 0.21),
                    Color(red: 0.04, green: 0.04, blue: 0.06)
                ]),
                startPoint: .bottom,
                endPoint: .top
            )
            
            // Star field
            GeometryReader { geometry in
                ZStack {
                    ForEach(0..<100) { _ in
                        Circle()
                            .fill(Color.white)
                            .frame(width: CGFloat.random(in: 1...3))
                            .position(
                                x: CGFloat.random(in: 0...geometry.size.width),
                                y: CGFloat.random(in: 0...geometry.size.height)
                            )
                            .opacity(Double.random(in: 0.3...1.0))
                    }
                }
            }
        }
        .ignoresSafeArea()
    }
}

struct FilePicker: View {
    @Binding var selectedFile: URL?
    
    var body: some View {
        VStack {
            Text("Selected file:")
                .font(.headline)
                .foregroundColor(.white)
            
            Text(selectedFile?.lastPathComponent ?? "No file selected")
                .font(.body)
                .foregroundColor(.gray)
            
            Button("Choose File") {
                // TODO: Implement file picker
                print("File picker would open here")
            }
            .padding(.vertical, 8)
            .background(Color.white.opacity(0.1))
            .foregroundColor(.white)
            .cornerRadius(8)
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