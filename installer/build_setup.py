"""打包方寸便签安装程序：发布产物 -> payload.zip -> 嵌入 unins.exe -> dist/EasyNotebook-Setup-<ver>.exe"""
import os
import shutil
import subprocess
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PUBLISH = os.path.join(ROOT, "publish")
SETUP = os.path.join(ROOT, "installer", "setup")
BUILD = os.path.join(ROOT, "installer", "build")
DIST = os.path.join(ROOT, "dist")
CSPROJ = os.path.join(SETUP, "EasyNotebookSetup.csproj")
VERSION = "2.0.0"


def run(cmd):
    print(">>", " ".join(cmd), flush=True)
    subprocess.run(cmd, check=True)


def build_unins():
    os.makedirs(BUILD, exist_ok=True)
    run(["dotnet", "build", CSPROJ, "-c", "Release", "-t:Rebuild", "-v", "q", "-nologo"])
    src = os.path.join(SETUP, "bin", "Release", "net472", "EasyNotebookSetup.exe")
    dst = os.path.join(BUILD, "unins.exe")
    shutil.copy2(src, dst)
    print("unins.exe", os.path.getsize(dst), "bytes")
    return dst


def make_payload():
    zpath = os.path.join(BUILD, "payload.zip")
    if os.path.exists(zpath):
        os.remove(zpath)
    n = 0
    raw = 0
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for dp, dn, fn in os.walk(PUBLISH):
            for f in sorted(fn):
                if f.lower().endswith(".pdb"):
                    continue
                full = os.path.join(dp, f)
                rel = os.path.relpath(full, PUBLISH).replace("\\", "/")
                z.write(full, rel)
                n += 1
                raw += os.path.getsize(full)
    print(f"payload: {n} files, raw {raw / 1048576:.1f} MB -> zip {os.path.getsize(zpath) / 1048576:.1f} MB")
    return zpath


def build_setup(unins, payload):
    out = os.path.join(BUILD, "out")
    if os.path.exists(out):
        shutil.rmtree(out)
    os.makedirs(out)
    run(["dotnet", "build", CSPROJ, "-c", "Release", "-t:Rebuild", "-v", "q", "-nologo",
         "-p:PayloadZip=" + payload, "-p:UninsExe=" + unins, "-p:OutputPath=" + out + "\\"])
    exe = os.path.join(out, "EasyNotebookSetup.exe")
    final = os.path.join(DIST, f"EasyNotebook-Setup-{VERSION}-x64.exe")
    os.makedirs(DIST, exist_ok=True)
    shutil.copy2(exe, final)
    print(f"setup: {final} ({os.path.getsize(final) / 1048576:.1f} MB)")
    return final


def main():
    if not os.path.exists(os.path.join(PUBLISH, "EasyNotebook.exe")):
        print("publish 目录缺少 EasyNotebook.exe，请先 dotnet publish")
        sys.exit(1)
    unins = build_unins()
    payload = make_payload()
    final = build_setup(unins, payload)
    print("done:", final)


if __name__ == "__main__":
    main()
