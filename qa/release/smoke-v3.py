import json, subprocess, sys, pathlib, hashlib
folder=pathlib.Path(sys.argv[1])
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest().upper()
def call(i,method,params=None):
 d={"jsonrpc":"2.0","id":i,"method":method}
 if params is not None:d["params"]=params
 return json.dumps(d)
for prefix,count in (("etabs",77),("safe",61)):
 exe=folder/"payload"/f"{prefix}-mcp.exe"
 lines=[call(1,"initialize",{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"release-smoke","version":"1"}}),json.dumps({"jsonrpc":"2.0","method":"notifications/initialized"}),call(2,"tools/list"),"{",call(3,"tools/call",{"name":prefix+"_get_status","arguments":{}}),call(4,"tools/call",{"name":prefix+"_delete_object","arguments":{}}),call(5,"ping")]
 r=subprocess.run([str(exe),"--stdio","--no-auto-attach"],input="\n".join(lines)+"\n",text=True,encoding="utf-8",capture_output=True,timeout=45)
 assert r.returncode==0 and not r.stderr.strip(),r.stderr
 replies=[json.loads(l) for l in r.stdout.splitlines()]
 by={x.get("id"):x for x in replies}
 assert by[1]["result"]["serverInfo"]["version"]=="3.0.0"
 tools=by[2]["result"]["tools"];assert len(tools)==count==len({x["name"] for x in tools})
 assert by[None]["error"]["code"]==-32700
 assert json.loads(by[3]["result"]["content"][0]["text"])["data"]["connected"] is False
 assert by[4].get("error") or by[4]["result"].get("isError") or '"status":"error"' in by[4]["result"]["content"][0]["text"].replace(" ",""),by[4]
 assert "result" in by[5]
 print(f"PASS {exe.name} {count} unique tools, v3.0.0, parse error recovery, disconnected status, rejected delete, ping, exit 0, SHA {digest(exe)}")
setup=folder/"setup"/"OptiStruct-MCP-Setup.exe"
for args,stdin,expect in [(["--verify-payloads"],"",0),([],"\n",0),([],"install\netabs\n\n",0),([],"install\netabs\ncodex\nno\n",0),(["--install","--apps","etabs","--clients","bogus"],"",1),(["--install","--apps","etabs,etabs","--clients","codex"],"",1)]:
 r=subprocess.run([str(setup),*args],input=stdin,text=True,capture_output=True,timeout=45)
 assert r.returncode==expect,(args,r.returncode,r.stdout,r.stderr)
 if args==["--verify-payloads"]:
  assert digest(folder/"payload"/"etabs-mcp.exe") in r.stdout
  assert digest(folder/"payload"/"safe-mcp.exe") in r.stdout
 print("PASS setup",args or repr(stdin),f"exit={expect}")
print("All exact packaged smoke checks passed; no actual client configuration edits.")
