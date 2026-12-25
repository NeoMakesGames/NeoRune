/* NeoCat browser transport. No ntfy, native helper, HTTP proxy or public signalling service. */
(function (root) {
  'use strict';
  const MAX_BODY = 16000, MAX_FRAME = 65536, PORT = 1;
  const encode = s => String(s).replace(/[\\| \t\r\n\f]/g, c => ({ '\\':'\\\\', '|':'\\p', ' ':'\\s', '\t':'\\t', '\r':'\\r', '\n':'\\n', '\f':'\\f' })[c]);
  function topic(mod, name) {
    let h = 7;
    for (let i = 0; i < name.length; i++) h = (h * 131 + name.charCodeAt(i)) % 2147483629;
    return 'nr1-' + mod + '-' + h;
  }
  function token() {
    const bytes = new Uint8Array(24); root.crypto.getRandomValues(bytes);
    return Array.from(bytes, n => n.toString(16).padStart(2, '0')).join('');
  }
  class Broker {
    constructor() { this.rooms = new Map(); this.sequence = 0; }
    configure(mod, body) {
      const names = body.split('\n').filter(Boolean), me = names[0];
      if (!/^[A-Za-z0-9_-]{1,100}$/.test(mod) || !me || names.length > 16 || names.some(n => n.length > 128 || /[\x00-\x1f]/.test(n))) throw Error('roster');
      let room = this.rooms.get(mod);
      if (!room || room.me !== me) {
        if (!room && this.rooms.size >= 32) throw Error('capacity');
        room = { mod, me, token: token(), topics: new Set(), connected: new Map(), messages: [], touched: Date.now() };
        this.rooms.set(mod, room);
      }
      const topics = new Set(names.map(n => topic(mod, n)));
      if (Array.from(room.topics).some(t => !topics.has(t))) { room.token = token(); room.messages = []; room.connected.clear(); }
      room.topics = topics; room.touched = Date.now();
      return room;
    }
    find(capability) { return Array.from(this.rooms.values()).find(r => r.token === capability); }
    request(message) {
      const room = this.find(message.room);
      if (!room) return { status: 403, body: 'room-unavailable' };
      if (message.op === 'join') {
        if (!room.topics.has(message.topic)) return { status: 403, body: 'topic' };
        room.connected.set(message.topic, Date.now());
        const ready = room.topics.size > 1 && Array.from(room.topics).every(t => Date.now() - (room.connected.get(t) || 0) < 20000);
        return { status: 200, body: ready ? 'ready' : 'waiting' };
      }
      room.messages = room.messages.filter(m => Date.now() - m.time * 1000 < 120000);
      if (message.op === 'post') {
        if (!room.topics.has(message.topic) || typeof message.body !== 'string' || new TextEncoder().encode(message.body).length > MAX_BODY) return { status: 403, body: 'payload' };
        room.messages.push({ id: String(++this.sequence), topic: message.topic, message: message.body, time: Math.floor(Date.now() / 1000), event: 'message' });
        if (room.messages.length > 1024) room.messages.shift();
        return { status: 200, body: '' };
      }
      if (message.op === 'poll') {
        const wanted = String(message.topics || '').split(',');
        if (wanted.length > 16 || wanted.some(t => !room.topics.has(t))) return { status: 403, body: 'topics' };
        const cursor = Number(message.since) || 0;
        let body = '';
        for (const item of room.messages) {
          if (!wanted.includes(item.topic) || Number(item.id) <= cursor) continue;
          const line = JSON.stringify(item);
          if (body.length && body.length + line.length > 24000) break;
          body += (body ? '\n' : '') + line;
        }
        return { status: 200, body };
      }
      return { status: 400, body: 'operation' };
    }
  }
  class Link {
    constructor(conn, incoming) {
      this.conn = conn; this.incoming = incoming; this.closed = false;
      this.pending = new Map(); this.nextId = 0; this.writes = Promise.resolve();
      this.readLoop();
    }
    async readLoop() {
      const decoder = new TextDecoder(); let buffer = '';
      try {
        while (!this.closed) {
          const bytes = await this.conn.read();
          if (!bytes || !bytes.length) break;
          buffer += decoder.decode(bytes, { stream: true });
          if (buffer.length > MAX_FRAME * 4) throw Error('frame');
          let end;
          while ((end = buffer.indexOf('\n')) >= 0) {
            const line = buffer.slice(0, end); buffer = buffer.slice(end + 1);
            if (line.length > MAX_FRAME) throw Error('frame');
            const frame = JSON.parse(line);
            if (!Number.isSafeInteger(frame.id) || frame.id < 1) throw Error('id');
            if (this.incoming) {
              const result = this.incoming(frame);
              await this.write({ id: frame.id, status: result.status, body: result.body });
            } else {
              if (!Number.isInteger(frame.status) || frame.status < 100 || frame.status > 599 || typeof frame.body !== 'string' || frame.body.length > MAX_FRAME) throw Error('response');
              const waiter = this.pending.get(frame.id);
              if (waiter) { this.pending.delete(frame.id); clearTimeout(waiter.timer); waiter.resolve(frame); }
            }
          }
        }
      } catch (_) { /* Never echo errors/frames: capabilities must stay out of logs. */ }
      this.close();
    }
    write(frame) {
      const line = JSON.stringify(frame) + '\n';
      if (line.length > MAX_FRAME || this.closed) return Promise.reject(Error('closed'));
      this.writes = this.writes.then(() => this.conn.write(new TextEncoder().encode(line)));
      return this.writes;
    }
    request(frame) {
      if (this.closed || this.pending.size >= 64) return Promise.reject(Error('closed'));
      const id = ++this.nextId;
      return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { this.pending.delete(id); reject(Error('timeout')); }, 10000);
        this.pending.set(id, { resolve, reject, timer });
        this.write(Object.assign({}, frame, { id })).catch(() => this.close());
      });
    }
    close() {
      if (this.closed) return;
      this.closed = true;
      try { this.conn.close(); } catch (_) {}
      for (const waiter of this.pending.values()) { clearTimeout(waiter.timer); waiter.reject(Error('closed')); }
      this.pending.clear();
    }
  }
  class Transport {
    constructor(api, output) {
      this.api = api; this.output = output; this.broker = new Broker(); this.routes = new Map();
      this.listener = null; this.listening = null; this.links = new Map(); this.incoming = new Set(); this.closed = false;
    }
    async listen() {
      if (!this.listening) {
        this.listening = this.api.listen({ derpMapURL: 'https://tailcat.dev/derpmap.json', verbose: false,
          onConnection: conn => {
            for (const link of this.incoming) if (link.closed) this.incoming.delete(link);
            if (this.closed || this.incoming.size >= 32) { setTimeout(() => conn.close(), 0); return; }
            const link = new Link(conn, request => this.broker.request(request)); this.incoming.add(link);
          }
        }).then(listener => { if (this.closed) { listener.close(); throw Error('closed'); } this.listener = listener; return listener; })
          .catch(() => { this.listening = null; throw Error('listen'); });
      }
      return this.listening;
    }
    async link(address) {
      let pending = this.links.get(address);
      if (!pending) {
        pending = this.api.dial({ addr: address, port: PORT, derpMapURL: 'https://tailcat.dev/derpmap.json', verbose: false })
          .then(conn => { const link = new Link(conn, null); if (this.closed) { link.close(); throw Error('closed'); } return link; })
          .catch(() => { this.links.delete(address); throw Error('dial'); });
        this.links.set(address, pending);
      }
      const link = await pending;
      if (link.closed) { this.links.delete(address); throw Error('closed'); }
      return link;
    }
    async rpc(route, frame) {
      frame.room = route.token;
      if (route.own) return this.broker.request(frame);
      return (await this.link(route.address)).request(frame);
    }
    async call(verb, path, body) {
      if (this.closed || typeof body !== 'string' || body.length > MAX_BODY) throw Error('request');
      if (path.startsWith('room/')) {
        if (verb !== 'POST') throw Error('verb');
        const mod = path.slice(5), room = this.broker.configure(mod, body);
        const listener = await this.listen();
        return { status: 200, body: listener.addr + '|' + PORT + '|' + room.token };
      }
      if (path.startsWith('connect/')) {
        if (verb !== 'POST') throw Error('verb');
        const mod = path.slice(8), room = this.broker.rooms.get(mod), parts = body.split('|');
        if (!room || parts.length !== 3 || !/^tc[A-Za-z0-9_-]{30,2048}$/.test(parts[0]) || parts[1] !== String(PORT) || !/^[A-Fa-f0-9]{48}$/.test(parts[2])) throw Error('offer');
        const old = this.routes.get(mod);
        const route = old && old.descriptor === body ? old : { descriptor: body, address: parts[0], token: parts[2], own: !!this.listener && parts[0] === this.listener.addr && parts[2] === room.token };
        this.routes.set(mod, route);
        for (const [address, pending] of this.links) {
          if (!Array.from(this.routes.values()).some(r => !r.own && r.address === address)) {
            this.links.delete(address); pending.then(link => link.close(), () => {});
          }
        }
        return this.rpc(route, { op: 'join', topic: topic(mod, room.me) });
      }
      if (!path.startsWith('data/')) throw Error('path');
      const rest = path.slice(5), slash = rest.indexOf('/'), mod = rest.slice(0, slash), route = this.routes.get(mod);
      if (slash < 1 || !route) throw Error('route');
      const suffix = rest.slice(slash + 1), split = suffix.indexOf('/json?since=');
      if (verb === 'POST' && suffix.indexOf('/') < 0) return this.rpc(route, { op: 'post', topic: suffix, body });
      if (verb === 'GET' && split >= 0) return this.rpc(route, { op: 'poll', topics: suffix.slice(0, split), since: suffix.slice(split + 12) });
      throw Error('path');
    }
    async heartbeat() {
      for (const [mod, route] of this.routes) {
        const room = this.broker.rooms.get(mod);
        if (room) try { await this.rpc(route, { op: 'join', topic: topic(mod, room.me) }); } catch (_) {}
      }
    }
    close() {
      this.closed = true;
      if (this.listener) this.listener.close();
      for (const link of this.incoming) link.close();
      for (const pending of this.links.values()) pending.then(link => link.close(), () => {});
      this.links.clear(); this.routes.clear();
    }
  }
  // Multiple RPC responses share one title/ack cycle. No addresses or payloads are written to console or URLs.
  function install(api) {
    let transport, epoch = '', sequence = 0, active = 0, busy = false, batchSequence = 0, queued = [], flushTimer;
    function flush() {
      flushTimer = null;
      if (busy || !queued.length) return;
      const batch = []; let size = 0;
      while (queued.length && batch.length < 16 && (size < 24000 || !batch.length)) {
        const item = queued.shift(); size += item.body.length; batch.push(item);
      }
      busy = true; batchSequence = ++sequence;
      root.document.title = 'NCAT1|' + epoch + '|' + batchSequence + '|' + batch.map(item => item.id + '|' + item.status + '|' + encode(item.body)).join('|');
    }
    function output(id, status, body) {
      if (queued.length >= 256) { transport.close(); return; }
      queued.push({ id, status, body });
      if (!flushTimer) flushTimer = setTimeout(flush, 0);
    }
    root.NeoCatHost = {
      start(value) {
        if (epoch === value) return;
        if (transport) transport.close();
        epoch = value; queued = []; busy = false; active = 0;
        transport = new Transport(api, output); output(0, 200, 'ready');
      },
      ack(value, id) { if (value === epoch && id === batchSequence) { busy = false; flush(); } },
      call(id, verb, path, body) {
        if (!transport || active >= 64) { output(id, 503, 'busy'); return; }
        const generation = epoch, instance = transport; active++;
        instance.call(verb, path, body).then(result => { if (epoch === generation) output(id, result.status, result.body); },
          () => { if (epoch === generation) output(id, 503, 'tailcat-unavailable'); }).finally(() => { if (epoch === generation) active--; });
      },
      close() { if (transport) transport.close(); queued = []; clearInterval(heartbeatTimer); }
    };
    const heartbeatTimer = setInterval(() => { if (transport && !transport.closed) transport.heartbeat(); }, 5000);
  }
  root.NeoCatProtocol = { Broker, Link, Transport, topic, install };
  if (typeof module !== 'undefined' && module.exports) module.exports = root.NeoCatProtocol;
})(typeof globalThis !== 'undefined' ? globalThis : window);
