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

    /// Rename in place so a failed migration never deletes or replaces either secret.
    func move(to account: String) throws {
        let status = SecItemUpdate(query as CFDictionary, [kSecAttrAccount as String: account] as CFDictionary)
        guard status == errSecSuccess else { throw changeError(status) }
    }

    private func changeError(_ status: OSStatus) -> ToolError {
        if status == errSecInvalidOwnerEdit || status == errSecAuthFailed {
            return .failed("Keychain denied this change. Another copy of \(AppName.current) may have saved the key. Check “\(service)” in Keychain Access.")
        }
        return Self.error(status)
    }

    /// Replaces the one there is; an empty one only removes it.
    func save(_ secret: String) throws {
        let data = Data(secret.utf8)
        let status = secret.isEmpty
            ? SecItemDelete(query as CFDictionary)
            : SecItemUpdate(query as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        if status == errSecItemNotFound {
            guard !secret.isEmpty else { return }
            let added = SecItemAdd(query.merging([kSecValueData as String: data, kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly]) { $1 } as CFDictionary, nil)
            guard added == errSecSuccess else { throw Self.error(added) }
            return
        }
        guard status == errSecSuccess else { throw changeError(status) }
    }

    private static func error(_ status: OSStatus) -> ToolError { .failed(SecCopyErrorMessageString(status, nil) as String? ?? "macOS error \(status)") }
}
