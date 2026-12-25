import sqlite3,sys,uuid,json
db=sqlite3.connect(sys.argv[1],timeout=10)
if sys.argv[2]=='seed':
    db.execute('ALTER TABLE computers DROP COLUMN additionalLogins')
    v={}
    for _,n,t,nn,d,pk in db.execute("pragma table_info('computers')"):
        v[n]={'TEXT':'','INTEGER':0,'REAL':1.0}.get(t.split()[0]) if nn else None
    v.update(id=str(uuid.uuid4()),name='Test Mac',host='127.0.0.1',port=5999,username='me',authenticates=1,remoteProtocol='vnc',networkQuality='localNetwork',quality='adaptive',additionalEndpoints='[]',keyboardSources='[]',highPerformanceDisplays='matchWindow',displayID=-1,usesHighPerformance=1,createdAt=1700000000000)
    db.execute(f"insert into computers ({','.join(v)}) values ({','.join('?'*len(v))})",list(v.values())); db.commit()
else:
    for r in db.execute('select username,authenticates,hex(password),additionalLogins from computers'): print(json.dumps(r))
