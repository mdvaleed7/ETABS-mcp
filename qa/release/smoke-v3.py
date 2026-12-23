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
 assert by[1]["result"]["serverInfo"]["version"]=="3.0.2"
 tools=by[2]["result"]["tools"];assert len(tools)==count==len({x["name"] for x in tools})
 assert by[None]["error"]["code"]==-32700
 assert json.loads(by[3]["result"]["content"][0]["text"])["data"]["connected"] is False
 assert by[4].get("error") or by[4]["result"].get("isError") or '"status":"error"' in by[4]["result"]["content"][0]["text"].replace(" ",""),by[4]
 assert "result" in by[5]
 print(f"PASS {exe.name} {count} unique tools, v3.0.2, parse error recovery, disconnected status, rejected delete, ping, exit 0, SHA {digest(exe)}")
for prefix,review_count,result_count in (("etabs",25,16),("safe",21,14)):
 exe=folder/"payload"/f"{prefix}-mcp.exe"
 for profile,count in (("review",review_count),("results",result_count)):
  uri=f"optistruct://{prefix}/workflow"
  lines=[call(1,"initialize",{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"profile-smoke","version":"1"}}),
         json.dumps({"jsonrpc":"2.0","method":"notifications/initialized"}),call(2,"tools/list"),call(3,"resources/list"),
         call(4,"resources/read",{"uri":uri}),call(5,"tools/call",{"name":prefix+"_delete_object","arguments":{"name":"QA_NOBODY","object_type":"Point"}}),
         call(6,"tools/call",{"name":prefix+"_get_status","arguments":{}}),call(7,"resources/read",{"uri":"file:///not-allowed"})]
  r=subprocess.run([str(exe),"--stdio","--no-auto-attach","--tool-profile",profile],input="\n".join(lines)+"\n",text=True,encoding="utf-8",capture_output=True,timeout=45)
  assert r.returncode==0 and not r.stderr.strip(),r.stderr
  out={x["id"]:x for x in map(json.loads,r.stdout.splitlines())}
  assert out[1]["result"]["serverInfo"]["version"]=="3.0.2"
  assert len(out[2]["result"]["tools"])==count and all(x["name"]!=prefix+"_delete_object" for x in out[2]["result"]["tools"])
  assert len(out[3]["result"]["resources"])==3 and out[4]["result"]["contents"][0]["uri"]==uri
  assert out[5]["result"]["isError"] and "startup profile" in out[5]["result"]["content"][0]["text"]
  assert json.loads(out[6]["result"]["content"][0]["text"])["data"]["connected"] is False
  assert out[7]["error"]["code"]==-32002
  print(f"PASS {exe.name} {profile} {count} tools, static resources, restricted delete, disconnected and clean exit")
setup=folder/"setup"/"OptiStruct-MCP-Setup.exe"
for args,stdin,expect in [(["--verify-payloads"],"",0),([],"\n",0),([],"install\netabs\n\n",0),([],"install\netabs\ncodex\nno\n",0),(["--install","--apps","etabs","--clients","bogus"],"",1),(["--install","--apps","etabs,etabs","--clients","codex"],"",1)]:
 r=subprocess.run([str(setup),*args],input=stdin,text=True,capture_output=True,timeout=45)
 assert r.returncode==expect,(args,r.returncode,r.stdout,r.stderr)
 if args==["--verify-payloads"]:
  assert digest(folder/"payload"/"etabs-mcp.exe") in r.stdout
  assert digest(folder/"payload"/"safe-mcp.exe") in r.stdout
 print("PASS setup",args or repr(stdin),f"exit={expect}")
r=subprocess.run([str(setup),"--verify-isolated-install"],input="",text=True,capture_output=True,timeout=120)
assert r.returncode==0,(r.returncode,r.stdout,r.stderr)
assert r.stdout.count("upgrade retains custom args/profile")==2 and r.stdout.count("scoped registration uninstall, preserving other fixture entries")==2,r.stdout
print(r.stdout)
print("All exact packaged smoke checks passed; no actual client configuration edits.")
