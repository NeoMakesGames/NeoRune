"""Real, isolated browser test of the bundled runtime. Never prints addresses, capabilities or response frames."""
import argparse
import json
import pathlib
import subprocess
import time
import urllib.request
import uuid
import websocket

root = pathlib.Path(__file__).resolve().parent.parent
parser = argparse.ArgumentParser()
parser.add_argument('--bootstrap-relay', action='store_true', help='Exchange the real connection descriptor through ntfy before dialing')
parser.add_argument('--web', default=str(root / 'artifacts/neocat-web-test/Mods/NeoCat/Web'))
args = parser.parse_args()
web = pathlib.Path(args.web).resolve()
chrome = pathlib.Path(r'C:\Program Files\Google\Chrome\Application\chrome.exe')
profile = root / 'artifacts' / ('neocat-web-profile-' + uuid.uuid4().hex)
profile.mkdir(parents=True)
process = subprocess.Popen([str(chrome), '--headless=new', '--no-first-run', '--no-default-browser-check',
    '--disable-extensions', '--disable-sync', '--remote-debugging-port=0', '--remote-allow-origins=*',
    '--user-data-dir=' + str(profile), (web / 'index.html').as_uri()],
    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
socket = None
try:
    deadline = time.monotonic() + 20
    while not (profile / 'DevToolsActivePort').exists():
        if time.monotonic() > deadline: raise RuntimeError('Isolated browser did not start')
        time.sleep(0.1)
    port = (profile / 'DevToolsActivePort').read_text().splitlines()[0]
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open('http://127.0.0.1:' + port + '/json/list') as response:
        pages = json.load(response)
    target = next(page for page in pages if page['type'] == 'page')
    socket = websocket.create_connection(target['webSocketDebuggerUrl'], timeout=20, origin='http://127.0.0.1')
    serial = 0
    def evaluate(expression):
        global serial
        serial += 1
        socket.send(json.dumps({'id': serial, 'method': 'Runtime.evaluate', 'params': {'expression': expression, 'returnByValue': True}}))
        while True:
            answer = json.loads(socket.recv())
            if answer.get('id') == serial:
                if 'exceptionDetails' in answer.get('result', {}): raise RuntimeError('Browser script failed; details withheld to protect session capabilities')
                return answer.get('result', {}).get('result', {}).get('value')
    deadline = time.monotonic() + 60
    while not evaluate("!!window.NeoCatHost"):
        if time.monotonic() > deadline: raise RuntimeError('Bundled WebAssembly did not initialize from file URL')
        time.sleep(0.2)
    print('PASS bundled local file runtime initialized', flush=True)
    evaluate('window.ncUseRelay=' + ('true' if args.bootstrap_relay else 'false'))
    evaluate(r"""
      window.ncResult={stage:'starting'};
      (async function(){
        var a,b;
        function check(value){if(!value)throw Error('assertion');}
        try{
          var api={listen:o=>tailcatListen(o),dial:o=>tailcatDial(o)};
          a=new NeoCatProtocol.Transport(api);b=new NeoCatProtocol.Transport(api);
          ncResult.stage='rooms';
          var offer=await a.call('POST','room/Demo','Alice\nBob');
          await b.call('POST','room/Demo','Bob\nAlice');
          check((await a.call('POST','connect/Demo',offer.body)).body==='waiting');
          if(window.ncUseRelay){
            ncResult.stage='bootstrap';
            window.ncOffer=offer.body;
            while(!window.ncRelayedOffer)await new Promise(resolve=>setTimeout(resolve,50));
            offer.body=window.ncRelayedOffer;
          }
          ncResult.stage='connection';
          check((await b.call('POST','connect/Demo',offer.body)).body==='ready');
          check((await a.call('POST','connect/Demo',offer.body)).body==='ready');
          ncResult.stage='messages';
          var text='こんにちは 😀  two spaces | literal\\n\nM\twave\t';
          var bob=NeoCatProtocol.topic('Demo','Bob'),alice=NeoCatProtocol.topic('Demo','Alice');
          var begin=performance.now();
          check((await b.call('POST','data/Demo/'+bob,text)).status===200);
          var received=await a.call('GET','data/Demo/'+bob+'/json?since=0','');
          var record=JSON.parse(received.body);check(record.message===text);
          check((await a.call('GET','data/Demo/'+bob+'/json?since='+record.id,'')).body==='');
          check((await a.call('POST','data/Demo/'+alice,'reply')).status===200);
          check(JSON.parse((await b.call('GET','data/Demo/'+alice+'/json?since=0','')).body).message==='reply');
          ncResult.milliseconds=Math.round(performance.now()-begin);
          ncResult.stage='bridge';
          NeoCatHost.start('integration');
          function decode(s){return s.replace(/\\([\\nrtfsp])/g,(_,c)=>({'\\':'\\',n:'\n',r:'\r',t:'\t',f:'\f',s:' ',p:'|'})[c]);}
          var pending=new Map(),request=0;
          var ticker=setInterval(function(){
            var p=document.title.split('|');if(p[0]!=='NCAT1'||p[1]!=='integration')return;
            for(var i=3;i+2<p.length;i+=3){var waiter=pending.get(+p[i]);if(waiter){pending.delete(+p[i]);waiter({status:+p[i+1],body:decode(p[i+2])});}}
            NeoCatHost.ack('integration',+p[2]);
          },10);
          async function call(verb,path,body){return new Promise((resolve,reject)=>{var id=++request;pending.set(id,resolve);NeoCatHost.call(id,verb,path,body);setTimeout(()=>{if(pending.delete(id))reject(Error('timeout'));},15000);});}
          var bridgeOffer=await call('POST','room/BridgeMod','Alice\nBob');check(bridgeOffer.status===200);
          check((await call('POST','connect/BridgeMod',bridgeOffer.body)).body==='waiting');
          var special='a  b|c\t\n\\こんにちは 😀';
          check((await call('POST','data/BridgeMod/'+NeoCatProtocol.topic('BridgeMod','Alice'),special)).status===200);
          var bridgeRecord=JSON.parse((await call('GET','data/BridgeMod/'+NeoCatProtocol.topic('BridgeMod','Alice')+'/json?since=0','')).body);
          check(bridgeRecord.message===special);
          clearInterval(ticker);
          ncResult.stage='cleanup';
          NeoCatHost.close();a.close();b.close();
          await new Promise(resolve=>setTimeout(resolve,1000));
          var c=new NeoCatProtocol.Transport(api);
          var again=await c.call('POST','room/Reconnect','Alice\nBob');
          check(again.status===200);c.close();
          await new Promise(resolve=>setTimeout(resolve,100));
          ncResult.stage='PASS';
        }catch(error){ncResult.error=error&&error.name||'Error';ncResult.failed=true;}
        finally{/* Isolated process teardown follows after reading the result. */}
      })();
    """)
    deadline = time.monotonic() + 90
    last_stage = ''
    relayed = False
    while True:
        result = evaluate('window.ncResult')
        if result.get('stage') != last_stage:
            last_stage = result.get('stage'); print('Live browser stage: ' + last_stage, flush=True)
        if result.get('stage') == 'bootstrap' and not relayed:
            descriptor = evaluate('window.ncOffer')
            topic = 'nr-cat-smoke-' + uuid.uuid4().hex
            payload = 'NCBOOT1\tDemo\tAlice\t' + descriptor
            request = urllib.request.Request('https://ntfy.sh/' + topic, data=payload.encode('utf-8'), headers={'Content-Type':'text/plain'}, method='POST')
            with urllib.request.urlopen(request, timeout=20) as response:
                if response.status != 200: raise RuntimeError('Bootstrap publish failed')
            found = []
            for attempt in range(6):
                with urllib.request.urlopen('https://ntfy.sh/' + topic + '/json?poll=1&since=30s', timeout=20) as response:
                    records = [json.loads(line) for line in response.read().decode('utf-8').splitlines() if line]
                found = [record['message'] for record in records if record.get('topic') == topic and record.get('event') == 'message' and record.get('message') == payload]
                if found: break
                time.sleep(2)
            if not found: raise RuntimeError('Bootstrap descriptor was not returned (' + str(len(records)) + ' records)')
            evaluate('window.ncRelayedOffer=' + json.dumps(found[-1].split('\t', 3)[3]))
            relayed = True
            print('PASS ntfy connection-descriptor bootstrap; application data stays on DERP', flush=True)
        if result.get('failed'): raise RuntimeError('Live test failed at ' + result['stage'] + ' (' + result['error'] + ')')
        if result.get('stage') == 'PASS': break
        if time.monotonic() > deadline: raise RuntimeError('Live browser test timed out at ' + result['stage'])
        time.sleep(0.25)
    print('PASS real two-endpoint Tailcat/DERP: bidirectional messages, Unicode, cursor, local title/ack bridge')
    print('Synthetic same-PC browser exchange: ' + str(result['milliseconds']) + ' ms (not two-PC latency)')
finally:
    if socket: socket.close()
    subprocess.run(['taskkill','/PID',str(process.pid),'/T','/F'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    process.wait(timeout=10)
