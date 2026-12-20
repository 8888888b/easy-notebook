"""启动一个发布目录并做冒烟检查：进程存活、主窗口出现、无 error.log。
用法：python tools/smoke_app.py <publish_dir> [seconds]
"""
import os
import shutil
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))
import uishot  # noqa: E402


def main():
    pub = os.path.abspath(sys.argv[1])
    wait = float(sys.argv[2]) if len(sys.argv) > 2 else 6.0
    appdata = os.path.join(os.environ["APPDATA"], "EasyNotebook")
    # 清掉旧配置与错误日志，保证按首次运行路径创建主窗口
    subprocess.run(["taskkill", "/F", "/IM", "EasyNotebook.exe"], capture_output=True)
    time.sleep(0.5)
    if os.path.isdir(appdata):
        shutil.rmtree(appdata, ignore_errors=True)

    exe = os.path.join(pub, "EasyNotebook.exe")
    env = dict(os.environ)
    env["EASYNOTEBOOK_UPDATE_API"] = "http://127.0.0.1:1"
    p = subprocess.Popen([exe], cwd=pub, env=env)
    t0 = time.time()
    win = None
    while time.time() - t0 < 35:
        if p.poll() is not None:
            break
        ws = [w for w in uishot.visible_windows(p.pid) if w["w"] > 600 and w["h"] > 400]
        if ws:
            win = ws[0]
            break
        time.sleep(0.3)
    startup = round(time.time() - t0, 2)
    alive = p.poll() is None
    time.sleep(max(0.5, wait))
    alive_after = p.poll() is None
    err = os.path.join(appdata, "error.log")
    err_text = open(err, encoding="utf-8", errors="replace").read() if os.path.exists(err) else ""
    print(f"startup={startup}s window={'yes' if win else 'NO'} alive={alive} alive_after={alive_after} exit={p.poll()}")
    if win:
        print(f"window: {win['title']!r} {win['w']}x{win['h']}")
    if err_text.strip():
        print("error.log:")
        print(err_text[-1500:])
    subprocess.run(["taskkill", "/F", "/IM", "EasyNotebook.exe"], capture_output=True)
    ok = alive_after and win is not None and not err_text.strip()
    print("SMOKE", "OK" if ok else "FAIL")
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
