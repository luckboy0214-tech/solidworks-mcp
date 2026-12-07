import readline from 'readline';

/**
 * Zero-dependency MCP (Model Context Protocol) JSON-RPC 2.0 Stdio Server Runtime.
 * Supports MCP protocol versions 2024-11-05 and 2025-03-26 over newline-delimited JSON stdio.
 * All diagnostics are strictly emitted to stderr so stdout remains pure JSON-RPC.
 */
export class McpStdioServer {
  constructor({ name, version, instructions = '' }) {
    this.serverInfo = { name, version };
    this.instructions = instructions;
    this.tools = new Map();
    this.resources = new Map();
  }

  registerTool({ name, description, inputSchema, handler }) {
    this.tools.set(name, {
      name,
      description,
      inputSchema: inputSchema || { type: 'object', properties: {} },
      handler
    });
  }

  registerResource({ uri, name, description, mimeType = 'application/json', handler }) {
    this.resources.set(uri, { uri, name, description, mimeType, handler });
  }

  log(...args) {
    process.stderr.write(`[${this.serverInfo.name}] ${args.join(' ')}\n`);
  }

  send(msg) {
    process.stdout.write(JSON.stringify(msg) + '\n');
  }

  sendResult(id, result) {
    this.send({ jsonrpc: '2.0', id, result });
  }

  sendError(id, code, message, data) {
    const err = { code, message };
    if (data !== undefined) err.data = data;
    this.send({ jsonrpc: '2.0', id, error: err });
  }

  async handleMessage(msg) {
    if (!msg || typeof msg !== 'object') return;
    const { id, method, params } = msg;

    // Notifications (no id) require no response
    if (id === undefined || id === null) {
      if (method === 'notifications/initialized') {
        this.log('Client initialized');
      }
      return;
    }

    try {
      switch (method) {
        case 'initialize': {
          const clientProto = params?.protocolVersion || '2024-11-05';
          const protocolVersion = ['2025-03-26', '2024-11-05'].includes(clientProto)
            ? clientProto
            : '2024-11-05';
          this.sendResult(id, {
            protocolVersion,
            capabilities: {
              tools: { listChanged: false },
              ...(this.resources.size > 0 ? { resources: { subscribe: false, listChanged: false } } : {})
            },
            serverInfo: this.serverInfo,
            ...(this.instructions ? { instructions: this.instructions } : {})
          });
          return;
        }

        case 'ping':
          this.sendResult(id, {});
          return;

        case 'tools/list': {
          const tools = Array.from(this.tools.values()).map(t => ({
            name: t.name,
            description: t.description,
            inputSchema: t.inputSchema
          }));
          this.sendResult(id, { tools });
          return;
        }

        case 'tools/call': {
          const toolName = params?.name;
          const args = params?.arguments || {};
          const tool = this.tools.get(toolName);
          if (!tool) {
            this.sendError(id, -32601, `Unknown tool: ${toolName}`);
            return;
          }
          try {
            const out = await tool.handler(args);
            const text = typeof out === 'string' ? out : JSON.stringify(out, null, 2);
            this.sendResult(id, {
              content: [{ type: 'text', text }],
              isError: false
            });
          } catch (err) {
            this.sendResult(id, {
              content: [{ type: 'text', text: `Error executing ${toolName}: ${err?.message || String(err)}` }],
              isError: true
            });
          }
          return;
        }

        case 'resources/list': {
          const resources = Array.from(this.resources.values()).map(r => ({
            uri: r.uri,
            name: r.name,
            description: r.description,
            mimeType: r.mimeType
          }));
          this.sendResult(id, { resources });
          return;
        }

        case 'resources/read': {
          const uri = params?.uri;
          const res = this.resources.get(uri);
          if (!res) {
            this.sendError(id, -32002, `Resource not found: ${uri}`);
            return;
          }
          const body = await res.handler();
          const text = typeof body === 'string' ? body : JSON.stringify(body, null, 2);
          this.sendResult(id, {
            contents: [{ uri, mimeType: res.mimeType, text }]
          });
          return;
        }

        case 'prompts/list':
          this.sendResult(id, { prompts: [] });
          return;

        default:
          this.sendError(id, -32601, `Method not found: ${method}`);
      }
    } catch (err) {
      this.sendError(id, -32603, err?.message || 'Internal server error');
    }
  }

  start() {
    process.stdin.setEncoding('utf8');
    const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
    rl.on('line', line => {
      const trimmed = line.trim();
      if (!trimmed || trimmed.startsWith('Content-Length:') || trimmed.startsWith('Content-Type:')) return;
      try {
        const msg = JSON.parse(trimmed);
        this.handleMessage(msg);
      } catch (e) {
        this.log('Parse error:', e.message);
      }
    });
    rl.on('close', () => process.exit(0));
    this.log(`Started v${this.serverInfo.version} on stdio`);
  }
}
