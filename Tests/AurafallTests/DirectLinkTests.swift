import Foundation
import IrohLib
import Testing
@testable import Aurafall

/// The phone's end of a direct link, on this Mac and without the internet.
@MainActor private final class DirectPhone {
    let endpoint: Endpoint, key: String
    var mac: EndpointAddr
    private var connection: Connection?

    init(_ ticket: String) async throws {
        let secret = SecretKey.generate()
        endpoint = try await Endpoint.bind(options: EndpointOptions(preset: presetMinimal(), secretKey: secret.toBytes(), alpns: [], relayMode: .disabled()))
        (mac, key) = (try EndpointTicket.fromString(str: ticket).endpointAddr(), endpoint.id().description)
    }

    func stream() async throws -> BiStream {
        if connection == nil || connection?.closeReason() != nil { connection = try await endpoint.connect(addr: mac, alpn: DirectLink.protocolName) }
        return try await connection!.openBi()
    }
    var isConnected: Bool { connection?.closeReason() == nil }
    func hangUp() { try? connection?.close(errorCode: 0, reason: Data()); connection = nil }

    /// Nil if the Mac hangs up.
    func ask(_ request: Data, for seconds: Double = 5) async -> Answer? {
        do {
            let stream = try await stream(), limit = Task { try await Task.sleep(for: .seconds(seconds)); hangUp() }
            defer { limit.cancel() }
            try await stream.send().writeAll(buf: request)
            let answer = Answer(try await stream.recv().readToEnd(sizeLimit: 1 << 24))
            try? await stream.send().finish()
            return answer.status == 0 ? nil : answer
        } catch { return nil }
    }
}

extension SharedAgentTests {
    @MainActor @Test func aPhoneGetsHereWithoutTailscale() async throws {
        let scene = try await PhoneScene(voice: true), link = scene.link, direct = link.direct, secret = SecretKey.generate().toBytes(), stored = direct.secret
        (direct.isLocal, direct.secret) = (true, { secret })
        defer { (direct.isLocal, direct.secret) = (false, stored); scene.end() }
        #expect(direct.ticket == nil)
        await direct.start()
        #expect(direct.state == .ready && link.isReachable)
        link.phones.newCode()
        let shown = try #require(link.pairingLink), parts = try #require(shown.firstMatch(of: #/^aurafall://pair\?link=(endpoint[a-z0-9]+)&code=([a-z0-9]{10})$/#))
        let phone = try await DirectPhone(String(parts.output.1)), stranger = try await DirectPhone(String(parts.output.1))
        func pairing(_ code: String) -> Data { scene.bytes("POST", "/v1/pair", nil, ["Host": ""], Data(#"{"code":"\#(code)","name":"Pixel","platform":"android"}"#.utf8)) }

        // A stranger can try a code and nothing else, not even the web app's files.
        for path in ["/", "/v1/state", "/v1/events", "/v1/screen"] { #expect(await stranger.ask(scene.bytes("GET", path, nil, ["Host": ""]))?.status ?? 404 > 400, "\(path)") }
        #expect(await stranger.ask(pairing("wrongwrong"))?.status == 403)
        let paired = try #require(await phone.ask(pairing(String(parts.output.2))))
        let token = try #require(paired.json["token"] as? String)
        #expect(paired.status == 200 && paired.json["host"] as? String == link.tailscale.host.flatMap { link.connection == .ready ? $0 : nil })
        #expect(link.phones.all.map(\.device) == [phone.key])
        #expect(await stranger.ask(pairing(String(parts.output.2)))?.status == 403)   // once only

        // From then on everything works as through Tailscale, several things at a time over one connection.
        func get(_ path: String, _ headers: [String: String] = [:]) -> Data { scene.bytes("GET", path, token, ["Host": ""].merging(headers) { $1 }) }
        #expect(await phone.ask(get("/v1/state"))?.json["phase"] as? String == "idle")
        let events = try await phone.stream()
        try await events.send().writeAll(buf: get("/v1/events"))
        var got = Data()
        func hears(_ text: String) async throws -> Bool {
            while got.range(of: Data(text.utf8)) == nil { let more = try await events.recv().read(sizeLimit: 1 << 16); if more.isEmpty { return false }; got += more }
            return true
        }
        #expect(try await hears(#""phase":"idle""#))
        #expect(await phone.ask(scene.bytes("POST", "/v1/say", token, ["Host": "", "X-Request-ID": UUID().uuidString], Data(#"{"text":"make a haiku"}"#.utf8)))?.json["status"] as? String == "accepted")
        #expect(try await hears(#""phase":"thinking""#))
        scene.claudeReplies("Here it is.")
        #expect(try await hears("Here it is."))
        let id = try #require(link.state(for: link.phones.all[0].id)["speech"] as? String)
        #expect(await phone.ask(get("/v1/speech/\(id)"))?.body.count == 44 + 2 * "Here it is.".count)
        #expect(await phone.ask(get("/v1/speech/\(id)/parts"))?.status == 200)
        #expect(await phone.ask(get("/"))?.status == 404)
        #expect(direct.ways[phone.key] == .direct)

        // After sleep it may have to start afresh. It is the same Mac then, and the phone comes back by itself.
        await direct.renew()
        #expect(direct.state == .ready)
        #expect(await AppControl.waitUntil(3) { !phone.isConnected })
        let anew = try #require(direct.ticket)
        #expect(try EndpointTicket.fromString(str: anew).endpointAddr().id().description == phone.mac.id().description)
        for one in [phone, stranger] { one.mac = try EndpointTicket.fromString(str: anew).endpointAddr() }   // here, without a relay, its port is another one now
        #expect(await phone.ask(get("/v1/state"))?.status == 200)

        // Its token is worth nothing on another device, nor is a token from there worth anything here.
        #expect(await stranger.ask(get("/v1/state"))?.status == 401)
        let other = try scene.pair()
        #expect(await phone.ask(scene.bytes("GET", "/v1/state", other.token, ["Host": ""]))?.status == 401)
        #expect(try await scene.ask("GET", "/v1/state", token).status == 200)   // but it may come through Tailscale instead

        // Paired once more it is the same phone, and once removed it is a stranger.
        link.phones.newCode()
        #expect(await phone.ask(pairing(link.phones.code!.text))?.status == 200)
        let again = link.phones.all.filter { $0.device == phone.key }
        #expect(again.count == 1 && link.phones.phone(withToken: token) == nil)
        link.remove(again[0].id)
        #expect(await AppControl.waitUntil(5) { direct.ways[phone.key] == nil })
        #expect(await phone.ask(get("/v1/state"))?.status ?? 401 == 401)

        await direct.stop()
        #expect(direct.state == .off && direct.ticket == nil)
        #expect(await AppControl.waitUntil(3) { !phone.isConnected })
        await direct.start()   // the same Mac again
        #expect(direct.ticket.map { (try? EndpointTicket.fromString(str: $0).endpointAddr().id().description) == phone.mac.id().description } == true)
        await direct.stop()
        for one in [phone, stranger] { try? await one.endpoint.close() }
    }
}
