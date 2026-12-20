import Foundation
import Network

/// Shared file transfer protocol for cross-platform device discovery and file transfer.
/// UDP broadcast on port 8910 for discovery, TCP on port 8911 for file transfer.
class FileTransferService: ObservableObject {
    static let discoveryPort: UInt16 = 8910
    static let transferPort: UInt16 = 8911
    
    @Published var discoveredDevices: [Device] = []
    @Published var transferProgress: TransferProgress?
    
    private var udpListener: NWListener?
    private var tcpListener: NWListener?
    
    func start() {
        startDiscoveryListener()
        startTransferListener()
    }
    
    func stop() {
        udpListener?.cancel()
        tcpListener?.cancel()
    }
    
    /// Send a file to a discovered device
    func sendFile(_ url: URL, to device: Device) {
        guard let fileInfo = try? url.resourceValues(forKeys: [.fileSizeKey, .nameKey]) else {
            return
        }
        
        let metadata = FileMetadata(
            fileName: fileInfo.name ?? "unknown",
            fileSize: Int64(fileInfo.fileSize ?? 0),
            fileType: url.pathExtension,
            timestamp: Date()
        )
        
        // Connect to device and send metadata + file
        let connection = NWConnection(host: NWEndpoint.Host(device.ipAddress), 
                                     port: NWEndpoint.Port(rawValue: Self.transferPort)!, 
                                     using: .tcp)
        
        connection.stateUpdateHandler = { state in
            switch state {
            case .ready:
                self.sendMetadata(metadata, via: connection)
                self.sendFileSize(url, via: connection)
            case .failed(let error):
                print("Connection failed: \(error)")
            default:
                break
            }
        }
        
        connection.start(queue: .global())
    }
    
    /// Broadcast a discovery request so nearby devices can see us
    func announce(deviceName: String) {
        let message = "DISCOVER:\(deviceName)"
        guard let data = message.data(using: .utf8) else { return }
        
        let broadcast = NWEndpoint.Host("255.255.255.255")
        let connection = NWConnection(host: broadcast, 
                                     port: NWEndpoint.Port(rawValue: Self.discoveryPort)!, 
                                     using: .udp)
        
        connection.send(content: data, completion: .contentProcessed { _ in
            connection.cancel()
        })
    }
    
    private func startDiscoveryListener() {
        do {
            udpListener = try NWListener(using: .udp, on: NWEndpoint.Port(rawValue: Self.discoveryPort)!)
            
            udpListener?.newConnectionHandler = { [weak self] connection in
                self?.handleDiscoveryConnection(connection)
            }
            
            udpListener?.start(queue: .global())
        } catch {
            print("Failed to start discovery listener: \(error)")
        }
    }
    
    private func startTransferListener() {
        do {
            tcpListener = try NWListener(using: .tcp, on: NWEndpoint.Port(rawValue: Self.transferPort)!)
            
            tcpListener?.newConnectionHandler = { [weak self] connection in
                self?.handleTransferConnection(connection)
            }
            
            tcpListener?.start(queue: .global())
        } catch {
            print("Failed to start transfer listener: \(error)")
        }
    }
    
    private func handleDiscoveryConnection(_ connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 1024) { [weak self] data, _, _, _ in
            guard let data = data, let message = String(data: data, encoding: .utf8) else {
                connection.cancel()
                return
            }
            
            if message.hasPrefix("DISCOVER:") {
                let deviceName = String(message.dropFirst(9))
                let device = Device(
                    name: deviceName,
                    ipAddress: connection.endpoint.debugDescription,
                    type: .iOS,
                    isAvailable: true
                )
                
                DispatchQueue.main.async {
                    self?.discoveredDevices.append(device)
                }
                
                // Send response
                let response = "RESPONSE:\(deviceName)"
                if let responseData = response.data(using: .utf8) {
                    connection.send(content: responseData, completion: .contentProcessed { _ in
                        connection.cancel()
                    })
                }
            }
        }
    }
    
    private func handleTransferConnection(_ connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, _, _ in
            guard let data = data, let json = String(data: data, encoding: .utf8) else {
                connection.cancel()
                return
            }
            
            // Parse metadata (simplified - in real app, use proper JSON decoding)
            print("Received transfer metadata: \(json)")
            
            // For prototype, just acknowledge receipt
            let response = "RECEIVED"
            if let responseData = response.data(using: .utf8) {
                connection.send(content: responseData, completion: .contentProcessed { _ in
                    connection.cancel()
                })
            }
        }
    }
    
    private func sendMetadata(_ metadata: FileMetadata, via connection: NWConnection) {
        // Simplified metadata sending - in real app, use proper JSON encoding
        let json = "{\"fileName\":\"\(metadata.fileName)\",\"fileSize\":\(metadata.fileSize),\"fileType\":\"\(metadata.fileType)\"}"
        if let data = json.data(using: .utf8) {
            connection.send(content: data, completion: .contentProcessed { _ in })
        }
    }
    
    private func sendFileSize(_ url: URL, via connection: NWConnection) {
        // In a real implementation, stream the file data in chunks
        // For prototype, just send a completion message
        let message = "FILE_COMPLETE"
        if let data = message.data(using: .utf8) {
            connection.send(content: data, completion: .contentProcessed { _ in
                connection.cancel()
            })
        }
    }
}

struct Device: Identifiable {
    let id = UUID()
    let name: String
    let ipAddress: String
    let type: DeviceType
    let isAvailable: Bool
    
    enum DeviceType {
        case windows
        case ios
        case android
        case macOS
        case linux
    }
}

struct FileMetadata {
    let fileName: String
    let fileSize: Int64
    let fileType: String
    let timestamp: Date
}

struct TransferProgress {
    let fileName: String
    let progress: Double
    let status: TransferStatus
    
    enum TransferStatus {
        case idle
        case searching
        case transferring
        case completed
        case failed
    }
}