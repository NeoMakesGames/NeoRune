'use strict';
const assert = require('node:assert/strict');
globalThis.crypto ??= require('node:crypto').webcrypto;
const { Broker, Transport, topic, install } = require('../src/NeoCat.Web/transport.js');

function pair() {
  const make = () => ({ queue: [], waits: [], closed: false,
    read() { if (this.queue.length) return Promise.resolve(this.queue.shift()); if (this.closed) return Promise.resolve(null); return new Promise(resolve => this.waits.push(resolve)); },
    take(bytes) { const waiter = this.waits.shift(); if (waiter) waiter(bytes); else this.queue.push(bytes); },
    async write(bytes) { if (this.closed || this.peer.closed) throw Error('closed'); for (let i=0;i<bytes.length;i+=7) this.peer.take(bytes.slice(i,i+7)); },
    close() { if (this.closed) return; this.closed=true; for (const waiter of this.waits) waiter(null); this.waits=[]; if (!this.peer.closed) this.peer.close(); }
  });
  const a=make(),b=make();a.peer=b;b.peer=a;a.port=b.port=1;return [a,b];
}
async function test() {
  const broker = new Broker(), room = broker.configure('Demo', 'Alice\nBob');
  assert.equal(broker.request({ room:room.token,op:'join',topic:topic('Demo','Alice') }).body,'waiting');
  assert.equal(broker.request({ room:room.token,op:'join',topic:topic('Demo','Bob') }).body,'ready');
  assert.equal(broker.request({ room:room.token,op:'post',topic:topic('Other','Bob'),body:'x' }).status,403);
  const old=room.token;broker.configure('Demo','Alice');assert.notEqual(old,room.token);
  assert.equal(broker.request({room:old,op:'poll',topics:topic('Demo','Alice')}).status,403);

  const listeners=new Map();let count=0,dials=0;
  const api={
    async listen(options){ const addr='tc'+String(++count).padStart(40,'A');listeners.set(addr,options);return{addr,close(){listeners.delete(addr);}}; },
    async dial(options){dials++;const host=listeners.get(options.addr);if(!host)throw Error('offline');const [client,server]=pair();host.onConnection(server);return client;}
  };
  const alice=new Transport(api),bob=new Transport(api);
  try {
    const a=await alice.call('POST','room/Demo','Alice\nBob');
    await bob.call('POST','room/Demo','Bob\nAlice');
    assert.equal((await alice.call('POST','connect/Demo',a.body)).body,'waiting');
    assert.equal((await bob.call('POST','connect/Demo',a.body)).body,'ready');
    assert.equal((await alice.call('POST','connect/Demo',a.body)).body,'ready');
    const payload='X\tid\tM\twave\t\nこんにちは 😀  two spaces | literal\\n';
    assert.equal((await bob.call('POST','data/Demo/'+topic('Demo','Bob'),payload)).status,200);
    const result=await alice.call('GET','data/Demo/'+topic('Demo','Bob')+'/json?since=0','');
    const item=JSON.parse(result.body);assert.equal(item.message,payload);
    assert.equal((await alice.call('GET','data/Demo/'+topic('Demo','Bob')+'/json?since='+item.id,'')).body,'');
    assert.equal((await bob.call('POST','data/Demo/'+topic('Other','Bob'),'bad')).status,403);
    const other=await alice.call('POST','room/SecondMod','Alice\nBob');
    await bob.call('POST','room/SecondMod','Bob\nAlice');
    await bob.call('POST','connect/SecondMod',other.body);
    assert.equal(dials,1,'mods share one connection to the same host');
    await assert.rejects(()=>bob.call('POST','https://ntfy.sh/forbidden','must-not-send'));
    for(let i=0;i<1100;i++)broker.request({room:room.token,op:'post',topic:topic('Demo','Alice'),body:'x'});
    assert.equal(room.messages.length,1024);
  } finally {alice.close();bob.close();}

  globalThis.document={title:''};
  install(api);NeoCatHost.start('epoch');
  await new Promise(resolve=>setTimeout(resolve,5));
  assert.equal(document.title.split('|')[0],'NCAT1');
  assert.equal(/\s/.test(document.title),false,'browser title contains no collapsible whitespace');
  NeoCatHost.close();
  console.log('PASS web transport: framed Unicode, shared links, scoped rooms, readiness, cursor, capability rotation, bounded retention, title bridge, no external URL route');
}
test().catch(error=>{console.error(error);process.exitCode=1;});
