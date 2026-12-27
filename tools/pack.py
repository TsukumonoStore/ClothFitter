import os,io,tarfile,hashlib
base=os.path.dirname(os.path.dirname(os.path.abspath(__file__)));dist=os.path.join(base,'dist');os.makedirs(dist,exist_ok=True)
src=os.path.join(base,'ClothFit');root=base;out=os.path.join(dist,'ClothFit.unitypackage')
import gzip,time,zipfile
now=int(time.time())
raw=open(out,'wb');gz=gzip.GzipFile(filename='',mode='wb',fileobj=raw,mtime=now)
tar=tarfile.open(fileobj=gz,mode='w',format=tarfile.USTAR_FORMAT)
z=zipfile.ZipFile(os.path.join(dist,'ClothFit.zip'),'w',zipfile.ZIP_DEFLATED)
def adddir(n):
    i=tarfile.TarInfo(n+'/');i.type=tarfile.DIRTYPE;i.mode=0o755;i.mtime=now;tar.addfile(i)
def add(n,b):
    i=tarfile.TarInfo(n);i.size=len(b);i.mode=0o644;i.mtime=now;tar.addfile(i,io.BytesIO(b))
paths=[src]
for d,ds,fs in os.walk(src):
    paths+= [os.path.join(d,x) for x in ds+fs]
for p in sorted(paths):
    rel='Assets/'+os.path.relpath(p,root);g=hashlib.md5(('clothfit-v1:'+rel).encode()).hexdigest()
    tail="  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    if os.path.isdir(p): body="folderAsset: yes\nDefaultImporter:\n"+tail
    elif p.endswith('.cs'): body="MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    elif p.endswith('.asmdef'): body="AssemblyDefinitionImporter:\n"+tail
    else: body="TextScriptImporter:\n"+tail
    adddir(g)
    if os.path.isfile(p): z.write(p,rel[7:])
    if rel!='Assets/ClothFit': z.writestr(rel[7:]+'.meta',f"fileFormatVersion: 2\nguid: {g}\n{body}")
    if os.path.isfile(p): add(g+'/asset',open(p,'rb').read())
    add(g+'/asset.meta',f"fileFormatVersion: 2\nguid: {g}\n{body}".encode());add(g+'/pathname',rel.encode())
tar.close()
gz.close();raw.close();z.close()
