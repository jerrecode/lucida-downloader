"""Linux release GUI test. Requires X11 on a private display, xdotool and ImageMagick."""
import sys, os, json, time, subprocess, tempfile, pathlib, threading, wave, io
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
P=pathlib.Path
exe=str(P(sys.argv[1]).resolve())
buf=io.BytesIO()
with wave.open(buf,'wb') as f:
    f.setparams((1,2,44100,0,'NONE','NONE'))
    f.writeframes(bytes(44100*2*32))
audio=buf.getvalue()
ranges=[]
class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        start=int(self.headers.get('Range','bytes=0-')[6:-1])
        ranges.append(start)
        self.send_response(206 if start else 200)
        if start:self.send_header('Content-Range',f'bytes {start}-{len(audio)-1}/{len(audio)}')
        self.send_header('Content-Length',str(len(audio)-start))
        self.send_header('ETag','"fixture"')
        self.end_headers()
        try:
            for i in range(start,len(audio),16384):
                self.wfile.write(audio[i:i+16384])
                time.sleep(.015 if start else .065)
        except OSError:pass
def wait(predicate):
    for _ in range(250):
        if predicate():return
        time.sleep(.1)
    raise RuntimeError('timeout waiting for '+str(predicate))
def shot(name):
    subprocess.run(['import','-window','root',str(P(sys.argv[2])/(name+'.png'))],check=True)
with tempfile.TemporaryDirectory() as h, ThreadingHTTPServer(('127.0.0.1',0),Handler) as server:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    env=dict(os.environ,HOME=h,XDG_DATA_HOME=h)
    home=P(h)/'lucida-downloader'
    dest=P(h)/'My audio'
    queue=home/'queue'
    queue.mkdir(parents=True)
    key='b'*32
    file=queue/(key+'.json')
    file.write_text(json.dumps(dict(Id=key,Source=dict(Url=f'http://127.0.0.1:{server.server_port}/tone.wav',Title='Night drive',Artist='Loops',Format='wav'),Root=str(dest),State='Queued')))
    def state():return json.loads(file.read_text())
    def start():return subprocess.Popen([exe],env=env)
    app=start()
    try:
        wait(lambda:state()['State']=='Downloading')
        time.sleep(3)
        shot('running')
        time.sleep(.35)
        shot('pulse')
        wait(lambda:state().get('ActiveMs',0)>=4800)
        app.kill()
        app.wait()
        size=next(dest.glob('*.part')).stat().st_size
        assert 0<size<len(audio)
        app=start()
        wait(lambda:state()['State']=='Paused')
        time.sleep(2)
        shot('paused')
        assert 'previous-unclean-exit' in (home/'.diagnostics'/'crashes.jsonl').read_text()
        subprocess.run(['xdotool','search','--onlyvisible','--name','lucida-downloader','windowfocus','mousemove','332','201','click','1','key','space'],check=True)
        time.sleep(.7)
        shot('resuming')
        wait(lambda:state()['State']=='Completed')
        assert ranges==[0,size],ranges
        with wave.open(str(next(dest.glob('*.wav'))),'rb') as result:
            assert result.readframes(result.getnframes())==audio[44:]
        assert state()['ActiveMs']>=4800
        print('PASS SIGKILL, crash marker, paused restart, validated resume at',size,'bytes, original PCM identical',flush=True)
    finally:
        if app.poll() is None: app.kill()
        app.wait()
        server.shutdown()
