import Foundation
import Network

/// Minimal MCP "streamable HTTP" server on 127.0.0.1 so the claude CLI can call our tools
/// in-process (screen, input and overlay all live in this app). Each request must carry a
/// per-launch bearer token so other local processes can't drive the mouse.
@MainActor
final class MCPServer {
    static let shared = MCPServer()
    let token = UUID().uuidString + UUID().uuidString
    private(set) var port: UInt16 = 0
    private var listener: NWListener?
    // The simulator implements only a subset of Mac tools. Never advertise unavailable actions.
    var guestTools: Set<String>?

    func start() throws {
        let params = NWParameters.tcp
        params.requiredLocalEndpoint = NWEndpoint.hostPort(host: "127.0.0.1", port: .any)
        let listener = try NWListener(using: params)
        listener.newConnectionHandler = { conn in
            Task { @MainActor in MCPServer.shared.handle(conn) }
        }
        let ready = DispatchSemaphore(value: 0)
        listener.stateUpdateHandler = { state in
            if case .ready = state { ready.signal() }
            if case .failed = state { ready.signal() }
        }
        listener.start(queue: .global())
        _ = ready.wait(timeout: .now() + 3)
        guard let p = listener.port?.rawValue, p != 0 else {
            listener.cancel()
            throw ToolError.failed("MCP server failed to start")
        }
        port = p
        self.listener = listener
    }

    private static let turnEndPath = "/turn-end"
    /// Settings that have Claude Code ask here, after a tool that can finish a request, whether to go on.
    func turnEnd() throws -> String {
        let hook: [String: Any] = ["type": "http", "url": "http://127.0.0.1:\(port)\(Self.turnEndPath)", "headers": ["Authorization": "Bearer \(token)"]]
        let hooks = ["hooks": ["PostToolUse": [["matcher": "mcp__aurafall__(do_steps|annotate|start_agents)", "hooks": [hook]]]]]
        return String(decoding: try JSONSerialization.data(withJSONObject: hooks), as: UTF8.self)
    }

    private func handle(_ conn: NWConnection) {
        conn.start(queue: .global())
        receive(conn, buffer: Data())
    }

    private func receive(_ conn: NWConnection, buffer: Data) {
        conn.receive(minimumIncompleteLength: 1, maximumLength: 1 << 20) { data, _, done, error in
            Task { @MainActor in
                var buf = buffer
                if let data { buf.append(data) }
                if let request = HTTPRequest.parse(buf) {
                    await self.respond(conn, to: request)
                } else if done || error != nil || buf.count > 16 << 20 {
                    conn.cancel()
                } else {
                    self.receive(conn, buffer: buf)
                }
            }
        }
    }

    private func respond(_ conn: NWConnection, to req: HTTPRequest) async {
        guard req.headers["authorization"] == "Bearer \(token)" else {
            return send(conn, status: "401 Unauthorized", body: nil)
        }
        guard req.method == "POST" else { return send(conn, status: "405 Method Not Allowed", body: nil) }
        guard let msg = try? JSONSerialization.jsonObject(with: req.body) as? [String: Any],
              req.path == Self.turnEndPath || msg["method"] is String else {
            return send(conn, status: "400 Bad Request", body: nil)
        }
        guard req.path != Self.turnEndPath else {
            return send(conn, status: "200 OK", body: try? JSONSerialization.data(withJSONObject: Agent.shared.isFinished ? ["continue": false, "stopReason": "finished"] : [:]))
        }
        guard let id = msg["id"] else { return send(conn, status: "202 Accepted", body: nil) }   // notification
        let result = await Self.result(for: msg["method"] as? String ?? "", params: msg["params"] as? [String: Any] ?? [:])
        var reply: [String: Any] = ["jsonrpc": "2.0", "id": id]
        switch result {
        case .success(let r): reply["result"] = r
        case .failure(let e): reply["error"] = ["code": -32601, "message": e.message]
        }
        send(conn, status: "200 OK", body: try? JSONSerialization.data(withJSONObject: reply, options: .sortedKeys))   // the same tools in another order would not be found in Claude's cache
    }

    static func result(for method: String, params: [String: Any]) async -> Result<[String: Any], ToolError> {
        switch method {
        case "initialize":
            return .success([
                "protocolVersion": params["protocolVersion"] as? String ?? "2025-06-18",
                "capabilities": ["tools": [:]],
                "serverInfo": ["name": "aurafall", "version": "1.0"],
            ])
        case "ping":
            return .success([:])
        case "tools/list":
            if Tools.standIn != nil, let guestTools = shared.guestTools {
                return .success(["tools": Tools.listed(guestTools.contains)])
            }
            return .success(["tools": Tools.listed() + ReactionLog.shared.tools])
        case "tools/call":
            guard let name = params["name"] as? String else { return .failure(.invalid("missing tool name")) }
            guard await Agent.shared.mayAct(name, params["arguments"] as? [String: Any] ?? [:]) else {
                return .success(ToolResult(text: "Not done: the user changed or stopped this request.", isError: true).json)
            }
            let id = (params["_meta"] as? [String: Any])?["claudecode/toolUseId"] as? String
            if let problem = Agent.shared.cutOffSteps(before: id) { return .success(ToolResult(text: problem, isError: true).json) }
            let result = await Tools.$turn.withValue(Agent.shared.turn) { await Tools.call(name, params["arguments"] as? [String: Any] ?? [:]) }
            return .success(result.json)
        default:
            return .failure(.invalid("Method not found: \(method)"))
        }
    }

    private func send(_ conn: NWConnection, status: String, body: Data?) {
        var head = "HTTP/1.1 \(status)\r\nConnection: close\r\nContent-Length: \(body?.count ?? 0)\r\n"
        if body != nil { head += "Content-Type: application/json\r\n" }
        var out = Data((head + "\r\n").utf8)
        if let body { out.append(body) }
        conn.send(content: out, completion: .contentProcessed { _ in conn.cancel() })
    }
}

struct HTTPRequest {
    var method: String
    var path: String   // without what follows a "?"
    var headers: [String: String]
    var body = Data()

    /// Returns nil until the full request (headers + Content-Length body) has arrived.
    static func parse(_ data: Data) -> HTTPRequest? {
        guard var (request, end) = head(data) else { return nil }
        let length = max(0, Int(request.headers["content-length"] ?? "0") ?? 0), body = data[end...]
        guard body.count >= length else { return nil }
        request.body = Data(body.prefix(length))
        return request
    }

    static let headEnd = Data("\r\n\r\n".utf8)

    /// The request without its body, and where that begins. A header sent twice is joined with a comma, so it can't pass for either value.
    static func head(_ data: Data) -> (request: HTTPRequest, end: Data.Index)? {
        guard let sep = data.range(of: headEnd), let head = String(data: data[..<sep.lowerBound], encoding: .utf8) else { return nil }
        let lines = head.components(separatedBy: "\r\n")
        guard let first = lines.first?.split(separator: " "), first.count >= 2 else { return nil }
        var headers: [String: String] = [:]
        for line in lines.dropFirst() {
            guard let colon = line.firstIndex(of: ":") else { continue }
            let value = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
            headers.merge([line[..<colon].lowercased(): value]) { "\($0),\($1)" }
        }
        return (HTTPRequest(method: String(first[0]), path: String(first[1].prefix { $0 != "?" }), headers: headers), sep.upperBound)
    }
}
