import Foundation
import Security

/// One secret in the login keychain. macOS lets no other app read it without asking the user.
struct Keychain {
    let service: String, account: String

    init(_ kind: String, account: String) { (service, self.account) = ("\(Bundle.main.bundleIdentifier ?? "aurafall-tests") \(kind)", account) }

    private var query: [String: Any] { [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account] }

    /// Whether there is one, without reading it.
    var exists: Bool { SecItemCopyMatching(query as CFDictionary, nil) == errSecSuccess }

    /// Nil if there is none. macOS asks the user if another build of the app saved it. On a locked Mac nobody sees that and the call
    /// never returns, so without `mayAsk` it fails instead. (kSecUseAuthenticationUIFail doesn't prevent it in this kind of keychain.)
    func read(mayAsk: Bool) throws -> String? {
        if !mayAsk { SecKeychainSetUserInteractionAllowed(false) }
        defer { if !mayAsk { SecKeychainSetUserInteractionAllowed(true) } }
        var found: AnyObject?
        let status = SecItemCopyMatching(query.merging([kSecReturnData as String: true]) { $1 } as CFDictionary, &found)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = found as? Data else { throw Self.error(status) }
        return String(data: data, encoding: .utf8)
    }

    /// Replaces the one there is; an empty one only removes it.
    func save(_ secret: String) throws {
        let removed = SecItemDelete(query as CFDictionary)
        if removed == errSecInvalidOwnerEdit { throw ToolError.failed("Another copy of \(AppName.current) saved the one there is. Delete “\(service)” in the Keychain Access app, then save again.") }
        guard removed == errSecSuccess || removed == errSecItemNotFound else { throw Self.error(removed) }
        guard !secret.isEmpty else { return }
        let status = SecItemAdd(query.merging([kSecValueData as String: Data(secret.utf8), kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly]) { $1 } as CFDictionary, nil)
        guard status == errSecSuccess else { throw Self.error(status) }
    }

    private static func error(_ status: OSStatus) -> ToolError { .failed(SecCopyErrorMessageString(status, nil) as String? ?? "macOS error \(status)") }
}
