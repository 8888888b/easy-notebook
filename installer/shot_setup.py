"""启动安装程序并按窗口比例点击截图：python shot_setup.py <prefix> <args> [wait_ms] [step;step;...]"""
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tools"))
import uishot  # noqa: E402

user32 = uishot.user32


def find_win(pid):
    wins = [w for w in uishot.visible_windows(pid) if w["title"] and w["w"] > 100]
    if not wins:
        wins = uishot.visible_windows(pid)
    wins.sort(key=lambda w: w["w"] * w["h"], reverse=True)
    return wins[0] if wins else None


def main():
    prefix = sys.argv[1]
    exe = sys.argv[2]
    args = sys.argv[3] if len(sys.argv) > 3 else ""
    wait = int(sys.argv[4]) if len(sys.argv) > 4 else 1800
    steps = sys.argv[5] if len(sys.argv) > 5 else ""

    proc = subprocess.Popen([exe] + ([args] if args else []))
    time.sleep(wait / 1000.0)
    w = find_win(proc.pid)
    if not w:
        print("no window")
        return

    def snap(name):
        ww = find_win(proc.pid) or w
        uishot.force_foreground(ww["hwnd"])
        time.sleep(0.35)
        ww = find_win(proc.pid) or w
        uishot.grab(ww["x"], ww["y"], ww["w"], ww["h"], f"{prefix}-{name}.png")
        print("shot", name, ww["w"], ww["h"], "alive", proc.poll() is None)

    snap("0")
    idx = 0
    for step in [s for s in steps.split(";") if s.strip()]:
        idx += 1
        parts = step.split(":", 1)
        cmd = parts[0]
        arg = parts[1] if len(parts) > 1 else ""
        ww = find_win(proc.pid) or w
        uishot.force_foreground(ww["hwnd"])
        time.sleep(0.3)
        ww = find_win(proc.pid) or w
        if cmd == "click":
            fx, fy = (float(v) for v in arg.split(","))
            uishot.click(ww["x"] + int(ww["w"] * fx), ww["y"] + int(ww["h"] * fy))
            time.sleep(0.45)
        elif cmd == "clickpx":
            x, y = (int(v) for v in arg.split(","))
            uishot.click(ww["x"] + x, ww["y"] + y)
            time.sleep(0.45)
        elif cmd == "wait":
            time.sleep(int(arg) / 1000.0)
        elif cmd == "type":
            uishot.type_text(arg)
            time.sleep(0.25)
        elif cmd == "shot":
            snap(arg)
            continue
        elif cmd == "close":
            break
        snap(f"{idx}-{cmd}")
    print("pid", proc.pid, "exit", proc.poll())


if __name__ == "__main__":
    main()
