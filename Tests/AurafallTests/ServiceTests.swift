import Foundation
import Testing
@testable import Aurafall

@Test func servicesNeedEncryptionOrThisMac() {
    #expect(Service(address: " https://api.deepseek.com/anthropic ", model: "deepseek-flash")?.isLocal == false)
    #expect(Service(address: "http://localhost:11434", model: "qwen3.5")?.isLocal == true)
    for address in ["http://api.deepseek.com/anthropic", "http://localhost.example.com", "file:///etc/passwd", "api.deepseek.com", ""] {
        #expect(Service(address: address, model: "m") == nil, "\(address)")
    }
    #expect(Service(address: "https://api.deepseek.com", model: " ") == nil)
}

@Test func aServiceNeverGetsTheClaudeSignIn() throws {
    let mine = ["PATH": "/bin", "ANTHROPIC_API_KEY": "sk-ant-mine", "ANTHROPIC_CUSTOM_HEADERS": "x: y", "CLAUDE_CODE_OAUTH_TOKEN": "mine", "CLAUDE_CODE_USE_BEDROCK": "1"]
    let service = try #require(Service(address: "https://api.deepseek.com/anthropic", model: "deepseek-flash"))
    #expect(service.environment(from: mine, key: "theirs") == [
        "PATH": "/bin", "ANTHROPIC_BASE_URL": "https://api.deepseek.com/anthropic", "ANTHROPIC_AUTH_TOKEN": "theirs",
        "ANTHROPIC_DEFAULT_SONNET_MODEL": "deepseek-flash", "ANTHROPIC_DEFAULT_OPUS_MODEL": "deepseek-flash", "ANTHROPIC_DEFAULT_HAIKU_MODEL": "deepseek-flash",
    ])
    // Without a token of its own, Claude Code would send the user's.
    #expect(service.environment(from: mine, key: nil)["ANTHROPIC_AUTH_TOKEN"]?.isEmpty == false)
}

@Test func presetsAreUsable() {
    for provider in Provider.allCases {
        guard let preset = provider.preset else { continue }
        #expect(Service(address: preset.address, model: preset.model) != nil, "\(provider)")
        #expect(URL(string: preset.keyPage)?.scheme == "https")
    }
}
