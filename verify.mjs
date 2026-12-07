import path from 'path';
import { fileURLToPath } from 'url';
import { spawn } from 'child_process';
import readline from 'readline';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function verify() {
  return new Promise((resolve, reject) => {
    const serverScript = path.join(__dirname, 'server.mjs');
    const child = spawn(process.execPath, [serverScript], {
      stdio: ['pipe', 'pipe', 'pipe']
    });

    const rl = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });
    const pending = new Map();
    let nextId = 1;

    rl.on('line', line => {
      const trimmed = line.trim();
      if (!trimmed) return;
      try {
        const msg = JSON.parse(trimmed);
        if (msg.id !== undefined && pending.has(msg.id)) {
          const { res } = pending.get(msg.id);
          pending.delete(msg.id);
          res(msg);
        }
      } catch {
        reject(new Error(`Non-JSON stdout line: ${trimmed}`));
      }
    });

    function rpc(method, params = {}) {
      const id = nextId++;
      return new Promise((res, rej) => {
        const timer = setTimeout(() => {
          pending.delete(id);
          rej(new Error(`RPC timeout on ${method}`));
        }, 20000);
        pending.set(id, {
          res: val => {
            clearTimeout(timer);
            res(val);
          }
        });
        child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
      });
    }

    (async () => {
      try {
        const init = await rpc('initialize', {
          protocolVersion: '2025-03-26',
          capabilities: {},
          clientInfo: { name: 'solidworks-mcp-verifier', version: '1.0.0' }
        });
        child.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: 'notifications/initialized' }) + '\n');

        const tools = await rpc('tools/list');
        const resources = await rpc('resources/list');
        const statusCall = await rpc('tools/call', { name: 'solidworks_status', arguments: {} });
        const scanCall = await rpc('tools/call', { name: 'list_cad_files', arguments: { directory: __dirname } });

        child.kill();
        resolve({
          serverInfo: init?.result?.serverInfo,
          protocolVersion: init?.result?.protocolVersion,
          toolCount: tools?.result?.tools?.length || 0,
          resourceCount: resources?.result?.resources?.length || 0,
          statusResult: JSON.parse(statusCall?.result?.content?.[0]?.text || '{}'),
          scanError: Boolean(scanCall?.result?.isError)
        });
      } catch (err) {
        child.kill();
        reject(err);
      }
    })();
  });
}

verify()
  .then(report => {
    console.log(JSON.stringify(report, null, 2));
    if (report.toolCount !== 14 || report.scanError) {
      console.error('Verification FAILED.');
      process.exit(1);
    }
    console.log('\nSOLIDWORKS 2025 MCP verification PASSED!');
  })
  .catch(err => {
    console.error(err);
    process.exit(1);
  });
