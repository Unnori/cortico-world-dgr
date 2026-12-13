/**
 * 回环 WebSocket 服务端（127.0.0.1:0）：
 * - 端口与 32 位十六进制口令原子写入发现文件，供游戏 Mod 主动发现与重连；
 * - 仅维护单个活跃游戏连接（新连接顶掉旧连接）；
 * - 全部定时器可取消且 .unref()，stop() 时发 bye 帧、关连接、校验 token 后清理发现文件。
 */
import { randomBytes } from 'node:crypto';
import { existsSync } from 'node:fs';
import { mkdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { WebSocketServer, type WebSocket } from 'ws';
import {
  BRIDGE_PROTOCOL_VERSION,
  SAY_STATUSES,
  isValidDecisionRequest,
  isValidRescueRequest,
  isValidRescueResult,
  isValidStateMessage,
  redactSensitive,
  type DecisionAckMessage,
  type DecisionRequestMessage,
  type GameEventMessage,
  type HelloMessage,
  type PlayerVoiceMessage,
  type RescueRequestMessage,
  type RescueResultMessage,
  type SayAckMessage,
  type StateMessage,
  type WelcomeMessage,
} from './protocol.ts';

export interface DgrBridgeOptions {
  /** 可选自定义发现文件路径；空串走默认 %LOCALAPPDATA%\Coopanion\dgr-bridge.json。 */
  discoveryFile?: string;
  getWelcomePayload: () => Omit<WelcomeMessage, 'type' | 'v'>;
  log: (line: string) => void;
  onHello: (hello: HelloMessage) => void;
  onState: (state: StateMessage) => void;
  onGameEvent: (event: GameEventMessage) => void;
  onDecisionRequest: (req: DecisionRequestMessage) => void;
  onDecisionAck: (ack: DecisionAckMessage) => void;
  onSayAck?: (ack: SayAckMessage) => void;
  onPlayerVoice: (voice: PlayerVoiceMessage) => void;
  onRescueRequest?: (req: RescueRequestMessage) => void;
  onRescueResult?: (res: RescueResultMessage) => void;
  onDisconnect: () => void;
}

const PING_MS = 10_000;
const PONG_TIMEOUT_MS = 30_000;
const HELLO_TIMEOUT_MS = 10_000;

export class DgrBridgeServer {
  private server: Server | null = null;
  private wss: WebSocketServer | null = null;
  private socket: WebSocket | null = null;
  private port = 0;
  private readonly token = randomBytes(16).toString('hex');
  private pingTimer: NodeJS.Timeout | null = null;
  private lastPong = Date.now();
  private hello: HelloMessage | null = null;
  private shuttingDown = false;

  constructor(private readonly opts: DgrBridgeOptions) {}

  get connected(): boolean {
    return this.socket !== null && this.socket.readyState === 1 && this.hello !== null;
  }

  get isRunning(): boolean {
    return this.server !== null;
  }

  get currentPort(): number {
    return this.port;
  }

  get currentHello(): HelloMessage | null {
    return this.hello;
  }

  get secretToken(): string {
    return this.token;
  }

  get discoveryFile(): string {
    const configured = this.opts.discoveryFile?.trim();
    if (configured) return resolve(configured);
    return join(process.env.LOCALAPPDATA ?? tmpdir(), 'Coopanion', 'dgr-bridge.json');
  }

  async start(): Promise<number> {
    if (this.server) return this.port;
    this.shuttingDown = false;

    this.server = createServer((_req, res) => {
      res.statusCode = 404;
      res.end('dgr bridge');
    });
    this.wss = new WebSocketServer({ server: this.server, path: '/bridge' });
    this.wss.on('connection', (ws) => this.accept(ws));

    await new Promise<void>((ready, fail) => {
      this.server!.once('error', fail);
      this.server!.listen(0, '127.0.0.1', () => {
        const addr = this.server!.address() as AddressInfo | null;
        if (!addr || typeof addr === 'string') {
          fail(new Error('unable to resolve bound loopback port'));
          return;
        }
        this.port = addr.port;
        ready();
      });
    });

    await this.writeDiscovery();
    this.pingTimer = setInterval(() => {
      try {
        this.ping();
      } catch (err) {
        this.safeLog(`ping error: ${messageOf(err)}`);
      }
    }, PING_MS);
    this.pingTimer.unref();
    this.safeLog(`bridge listening on 127.0.0.1:${this.port}`);
    return this.port;
  }

  async stop(): Promise<void> {
    this.shuttingDown = true;
    if (this.pingTimer) clearInterval(this.pingTimer);
    this.pingTimer = null;

    if (this.socket && this.socket.readyState === 1) {
      this.send({ type: 'bye', reason: 'world_stopping' });
    }
    try {
      this.socket?.close(1000, 'world_stopping');
    } catch {
      // 连接已关闭
    }
    this.socket = null;
    this.hello = null;

    if (this.wss) {
      for (const client of this.wss.clients) if (client.readyState === 1) client.close(1000, 'world_stopping');
      this.wss.close();
      this.wss = null;
    }
    if (this.server) {
      const srv = this.server;
      this.server = null;
      await new Promise<void>((done) => srv.close(() => done()));
    }

    await this.removeDiscovery();
    this.port = 0;
    this.safeLog('bridge stopped');
  }

  send(payload: unknown): boolean {
    const socket = this.socket;
    if (!socket || socket.readyState !== 1) return false;
    try {
      socket.send(JSON.stringify(payload));
      return true;
    } catch {
      return false;
    }
  }

  private accept(ws: WebSocket): void {
    if (this.shuttingDown) {
      ws.close(4002, 'shutting_down');
      return;
    }

    // Authenticate the candidate before replacing a live game and invalidating its turn.
    let authenticated = false;
    const helloTimeout = setTimeout(() => ws.close(4003, 'hello_timeout'), HELLO_TIMEOUT_MS).unref();

    ws.on('message', (raw) => {
      try {
        const parsed = JSON.parse(raw.toString()) as unknown;
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return;
        const msg = parsed as Record<string, unknown>;
        if (this.shuttingDown || ws.readyState !== 1) return;
        if (!authenticated) {
          if (msg.type !== 'hello') return;
          if (msg.v !== BRIDGE_PROTOCOL_VERSION || msg.token !== this.token) {
            ws.close(4001, 'bad_token');
            return;
          }
          authenticated = true;
          clearTimeout(helloTimeout);
          const previous = this.socket;
          this.socket = ws;
          this.hello = null;
          if (previous) {
            previous.close(4000, 'replaced');
            this.opts.onDisconnect();
          }
        }
        this.ingest(ws, msg);
      } catch (err) {
        this.safeLog(`bad message: ${messageOf(err)}`);
      }
    });

    ws.on('close', () => {
      clearTimeout(helloTimeout);
      if (this.socket === ws) {
        const wasHandshaked = this.hello !== null;
        this.socket = null;
        this.hello = null;
        if (wasHandshaked) {
          this.opts.onDisconnect();
        }
      }
    });

    ws.on('error', () => {
      clearTimeout(helloTimeout);
      if (this.socket === ws) {
        const connected = this.hello !== null;
        this.socket = null;
        this.hello = null;
        if (connected) this.opts.onDisconnect();
      }
    });
  }

  private ingest(ws: WebSocket, msg: Record<string, unknown>): void {
    if (ws !== this.socket || this.shuttingDown) return;
    const type = typeof msg.type === 'string' ? msg.type : '';

    if (!this.hello) {
      if (type !== 'hello') return;
      const hello = msg as unknown as HelloMessage;
      this.hello = hello;
      this.lastPong = Date.now();

      const welcome: WelcomeMessage = {
        type: 'welcome',
        v: BRIDGE_PROTOCOL_VERSION,
        ...this.opts.getWelcomePayload(),
      };
      this.send(welcome);
      this.safeLog(`hello accepted from mod ${hello.modVersion ?? '?'}`);
      this.opts.onHello(hello);
      return;
    }

    switch (type) {
      case 'pong':
        this.lastPong = Date.now();
        break;
      case 'state':
        if (isValidStateMessage(msg)) {
          this.opts.onState(msg);
        }
        break;
      case 'event':
        if (typeof msg.kind === 'string' && typeof msg.summaryZh === 'string') {
          this.opts.onGameEvent(msg as unknown as GameEventMessage);
        }
        break;
      case 'decision_request':
        if (isValidDecisionRequest(msg)) {
          this.opts.onDecisionRequest(msg);
        }
        break;
      case 'decision_ack':
        if (typeof msg.turnToken === 'string' && typeof msg.executedActionId === 'string') {
          this.opts.onDecisionAck(msg as unknown as DecisionAckMessage);
        }
        break;
      case 'say_ack':
        if (typeof msg.requestId === 'string' && SAY_STATUSES.some((status) => status === msg.status)) {
          this.opts.onSayAck?.({ type: 'say_ack', requestId: msg.requestId, status: msg.status as SayAckMessage['status'] });
        }
        break;
      case 'player_voice':
        if (typeof msg.transcript === 'string' && msg.transcript.trim().length > 0) {
          this.opts.onPlayerVoice(msg as unknown as PlayerVoiceMessage);
        }
        break;
      case 'rescue_request':
        if (isValidRescueRequest(msg)) {
          this.opts.onRescueRequest?.(msg);
        }
        break;
      case 'rescue_result':
        if (isValidRescueResult(msg)) {
          this.opts.onRescueResult?.(msg);
        }
        break;
      default:
        break;
    }
  }

  private ping(): void {
    if (!this.socket || this.socket.readyState !== 1) return;
    if (Date.now() - this.lastPong > PONG_TIMEOUT_MS) {
      this.safeLog('pong timeout; closing socket');
      try {
        this.socket.close(4004, 'pong_timeout');
      } catch {
        // 已关闭
      }
      return;
    }
    this.send({ type: 'ping', t: Date.now() });
  }

  private async writeDiscovery(): Promise<void> {
    const file = this.discoveryFile;
    await mkdir(dirname(file), { recursive: true });
    const welcome = this.opts.getWelcomePayload();
    const payload = {
      v: BRIDGE_PROTOCOL_VERSION,
      port: this.port,
      token: this.token,
      pid: process.pid,
      lang: welcome.lang,
      startedAt: new Date().toISOString(),
    };
    const tmp = `${file}.${process.pid}.${randomBytes(4).toString('hex')}.tmp`;
    try {
      await writeFile(tmp, JSON.stringify(payload), { encoding: 'utf8', flag: 'wx', mode: 0o600 });
      await rename(tmp, file);
    } finally {
      if (existsSync(tmp)) {
        await rm(tmp, { force: true }).catch(() => {});
      }
    }
    this.safeLog(`discovery file written (port=${this.port})`);
  }

  private async removeDiscovery(): Promise<void> {
    const file = this.discoveryFile;
    try {
      const raw = await readFile(file, 'utf8');
      const parsed = JSON.parse(raw) as { token?: string };
      if (parsed.token !== this.token) return;
      await rm(file, { force: true });
    } catch {
      // 文件不存在或已属其他实例
    }
  }

  private safeLog(line: string): void {
    this.opts.log(redactSensitive(line, this.token));
  }
}

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
