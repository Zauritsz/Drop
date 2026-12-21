import SwiftUI
import Network

struct ContentView: View {
    @StateObject private var transferService = FileTransferService()
    @State private var isTransferring = false
    @State private var selectedFile: String?
    @State private var showFilePicker = false
    @State private var discoveredDevices: [Device] = []
    
    var body: some View {
        VStack(spacing: 30) {
            // Header
            VStack(spacing: 8) {
                Text("Drop")
                    .font(.system(size: 48, weight: .bold, design: .rounded))
                    .foregroundColor(.primary)
                
                Text("Seamless file sharing")
                    .font(.subheadline)
                    .foregroundColor(.secondary)
            }
            
            // Main Drop Button
            Button(action: {
                isTransferring.toggle()
                if isTransferring {
                    startTransfer()
                } else {
                    stopTransfer()
                }
            }) {
                ZStack {
                    Circle()
                        .fill(
                            LinearGradient(
                                colors: isTransferring ? 
                                    [.blue, .cyan] : 
                                    [.purple, .indigo],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .frame(width: 200, height: 200)
                        .shadow(color: isTransferring ? .blue : .purple, radius: 20, x: 0, y: 10)
                    
                    VStack(spacing: 8) {
                        Image(systemName: isTransferring ? "arrow.up.circle.fill" : "arrow.down.circle.fill")
                            .font(.system(size: 40))
                            .foregroundColor(.white)
                        
                        Text(isTransferring ? "Sending..." : "Drop")
                            .font(.title2)
                            .fontWeight(.semibold)
                            .foregroundColor(.white)
                    }
                }
            }
            .buttonStyle(PlainButtonStyle())
            .scaleEffect(isTransferring ? 1.1 : 1.0)
            .animation(.easeInOut(duration: 0.3), value: isTransferring)
            
            // Discovered Devices
            if !discoveredDevices.isEmpty {
                VStack(spacing: 12) {
                    Text("Available Devices")
                        .font(.headline)
                        .foregroundColor(.primary)
                    
                    LazyVStack(spacing: 8) {
                        ForEach(discoveredDevices, id: \.Id) { device in
                            DeviceRow(device: device)
                        }
                    }
                }
                .padding()
                .background(
                    RoundedRectangle(cornerRadius: 16)
                        .fill(.ultraThinMaterial)
                        .shadow(color: .black.opacity(0.1), radius: 10, x: 0, y: 5)
                )
            }
            
            // File Picker
            if showFilePicker {
                FilePickerView(selectedFile: $selectedFile, isPresented: $showFilePicker)
            }
        }
        .padding()
        .background(
            LinearGradient(
                colors: [Color(.systemBackground), Color(.secondarySystemBackground)],
                startPoint: .top,
                endPoint: .bottom
            )
            .ignoresSafeArea()
        )
        .onAppear {
            setupTransferService()
        }
    }
    
    private func setupTransferService() {
        transferService.deviceFound = { device in
            DispatchQueue.main.async {
                if !discoveredDevices.contains(where: { $0.Id == device.Id }) {
                    discoveredDevices.append(device)
                }
            }
        }
        
        transferService.transferProgress = { progress in
            DispatchQueue.main.async {
                // Update UI with transfer progress
                print("Transfer progress: \(progress.fileName) - \(progress.status)")
            }
        }
        
        Task {
            await transferService.start()
        }
    }
    
    private func startTransfer() {
        showFilePicker = true
    }
    
    private func stopTransfer() {
        showFilePicker = false
        selectedFile = nil
    }
}

struct DeviceRow: View {
    let device: Device
    
    var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 4) {
                Text(device.name)
                    .font(.headline)
                    .foregroundColor(.primary)
                
                Text(device.ipAddress)
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
            
            Spacer()
            
            Image(systemName: deviceIcon(for: device.type))
                .font(.title2)
                .foregroundColor(.blue)
        }
        .padding()
        .background(
            RoundedRectangle(cornerRadius: 12)
                .fill(.thinMaterial)
        )
    }
    
    private func deviceIcon(for type: Device.DeviceType) -> String {
        switch type {
        case .iOS:
            return "iphone"
        case .macOS:
            return "laptopcomputer"
        case .windows:
            return "desktopcomputer"
        case .android:
            return "ipad"
        default:
            return "device.fill"
        }
    }
}

struct FilePickerView: View {
    @Binding var selectedFile: String?
    @Binding var isPresented: Bool
    
    var body: some View {
        VStack(spacing: 20) {
            Text("Choose File Type")
                .font(.title2)
                .fontWeight(.semibold)
            
            LazyVStack(spacing: 12) {
                FileOptionButton(
                    icon: "photo",
                    title: "Photos & Videos",
                    description: "Share from your camera roll"
                ) {
                    selectedFile = "photo"
                    isPresented = false
                }
                
                FileOptionButton(
                    icon: "doc.text",
                    title: "Documents",
                    description: "PDFs, Word docs, and more"
                ) {
                    selectedFile = "document"
                    isPresented = false
                }
                
                FileOptionButton(
                    icon: "person.crop.circle",
                    title: "Contacts",
                    description: "Share contact information"
                ) {
                    selectedFile = "contact"
                    isPresented = false
                }
                
                FileOptionButton(
                    icon: "link",
                    title: "Links",
                    description: "Share URLs or app links"
                ) {
                    selectedFile = "link"
                    isPresented = false
                }
                
                FileOptionButton(
                    icon: "folder",
                    title: "Folders",
                    description: "Send entire folders"
                ) {
                    selectedFile = "folder"
                    isPresented = false
                }
            }
            
            Button("Cancel") {
                isPresented = false
            }
            .foregroundColor(.red)
        }
        .padding()
        .background(
            RoundedRectangle(cornerRadius: 20)
                .fill(.ultraThinMaterial)
                .shadow(color: .black.opacity(0.2), radius: 20, x: 0, y: 10)
        )
    }
}

struct FileOptionButton: View {
    let icon: String
    let title: String
    let description: String
    let action: () -> Void
    
    var body: some View {
        Button(action: action) {
            HStack {
                Image(systemName: icon)
                    .font(.title2)
                    .foregroundColor(.blue)
                    .frame(width: 30)
                
                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.headline)
                        .foregroundColor(.primary)
                    
                    Text(description)
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
                
                Spacer()
                
                Image(systemName: "chevron.right")
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
            .padding()
            .background(
                RoundedRectangle(cornerRadius: 12)
                    .fill(.thinMaterial)
            )
        }
        .buttonStyle(PlainButtonStyle())
    }
}

#Preview {
    ContentView()
}