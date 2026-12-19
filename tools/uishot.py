"""启动应用、按客户区比例点击、把窗口截图保存为 PNG（纯 ctypes + zlib，不依赖 PIL）。"""
import ctypes
import ctypes.wintypes as wt
import os
import struct
import subprocess
import sys
import time
import zlib

EXE = os.environ.get(
    "EN_EXE",
    r"E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe")

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
user32.SetProcessDPIAware()

SRCCOPY = 0x00CC0020
DIB_RGB_COLORS = 0


class RECT(ctypes.Structure):
    _fields_ = [("l", ctypes.c_long), ("t", ctypes.c_long), ("r", ctypes.c_long), ("b", ctypes.c_long)]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", wt.DWORD), ("biWidth", ctypes.c_long), ("biHeight", ctypes.c_long),
        ("biPlanes", wt.WORD), ("biBitCount", wt.WORD), ("biCompression", wt.DWORD),
        ("biSizeImage", wt.DWORD), ("biXPelsPerMeter", ctypes.c_long),
        ("biYPelsPerMeter", ctypes.c_long), ("biClrUsed", wt.DWORD), ("biClrImportant", wt.DWORD),
    ]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", wt.DWORD * 3)]


def visible_windows(pid):
    rows = []

    def cb(hwnd, lp):
        p = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
        if p.value == pid and user32.IsWindowVisible(hwnd):
            r = RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(r))
            t = ctypes.create_unicode_buffer(256)
            user32.GetWindowTextW(hwnd, t, 256)
            c = ctypes.create_unicode_buffer(256)
            user32.GetClassNameW(hwnd, c, 256)
            rows.append({
                "hwnd": hwnd, "title": t.value, "cls": c.value,
                "x": r.l, "y": r.t, "w": r.r - r.l, "h": r.b - r.t,
            })
        return True

    user32.EnumWindows(ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)(cb), 0)
    return rows


def client_rect(hwnd):
    r = RECT()
    user32.GetClientRect(hwnd, ctypes.byref(r))
    pt = wt.POINT(0, 0)
    user32.ClientToScreen(hwnd, ctypes.byref(pt))
    return pt.x, pt.y, r.r - r.l, r.b - r.t


def capture_rows(x, y, w, h):
    hdc = user32.GetDC(0)
    mem = gdi32.CreateCompatibleDC(hdc)
    bmp = gdi32.CreateCompatibleBitmap(hdc, w, h)
    gdi32.SelectObject(mem, bmp)
    gdi32.BitBlt(mem, 0, 0, w, h, hdc, x, y, SRCCOPY)

    bi = BITMAPINFO()
    bi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bi.bmiHeader.biWidth = w
    bi.bmiHeader.biHeight = -h
    bi.bmiHeader.biPlanes = 1
    bi.bmiHeader.biBitCount = 32
    bi.bmiHeader.biCompression = 0

    buf = ctypes.create_string_buffer(w * h * 4)
    gdi32.GetDIBits(mem, bmp, 0, h, buf, ctypes.byref(bi), DIB_RGB_COLORS)
    gdi32.DeleteObject(bmp)
    gdi32.DeleteDC(mem)
    user32.ReleaseDC(0, hdc)
    return bytes(buf), w, h


def rows_to_png(raw, w, h, path):
    rows = []
    view = memoryview(raw)
    for row in range(h):
        line = view[row * w * 4:(row + 1) * w * 4]
        out = bytearray(w * 3)
        for i in range(w):
            b, g, r = line[i * 4], line[i * 4 + 1], line[i * 4 + 2]
            out[i * 3] = r
            out[i * 3 + 1] = g
            out[i * 3 + 2] = b
        rows.append(b"\x00" + bytes(out))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(b"".join(rows), 6))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def grab(x, y, w, h, path):
    raw, w, h = capture_rows(x, y, w, h)
    rows_to_png(raw, w, h, path)


def find_input_box(raw, w, h):
    """在图里找输入框：一对相隔 45-110px、宽度超过半屏的浅灰横线。"""
    centers = []
    step = 1
    for y in range(int(h * 0.4), h):
        base = y * w * 4
        best = cur = 0
        for x in range(int(w * 0.18), int(w * 0.95), step):
            i = base + x * 4
            b, g, r = raw[i], raw[i + 1], raw[i + 2]
            lum = (r + g + b) / 3
            if abs(r - g) < 8 and abs(g - b) < 8 and 185 < lum < 242:
                cur += 1
                best = max(best, cur)
            else:
                cur = 0
        if best > w * 0.45:
            if centers and y - centers[-1][-1] <= 2:
                centers[-1].append(y)
            else:
                centers.append([y])
    mids = [sum(g) / len(g) for g in centers]
    pairs = [(a, b) for a, b in zip(mids, mids[1:]) if 65 <= b - a <= 92]
    if pairs:
        print("candidate pairs", pairs)
    return pairs[0] if pairs else None


def click(x, y):
    user32.SetCursorPos(x, y)
    time.sleep(0.05)
    user32.mouse_event(0x0002, 0, 0, 0, 0)
    time.sleep(0.06)
    user32.mouse_event(0x0004, 0, 0, 0, 0)


def hotkey_main():
    for vk in (0x11, 0x12, 0x4D):
        user32.keybd_event(vk, user32.MapVirtualKeyW(vk, 0), 0, 0)
    for vk in (0x4D, 0x12, 0x11):
        user32.keybd_event(vk, user32.MapVirtualKeyW(vk, 0), 2, 0)


def hotkey_ctrl_j():
    for vk in (0x11, 0x4A):
        user32.keybd_event(vk, user32.MapVirtualKeyW(vk, 0), 0, 0)
    for vk in (0x4A, 0x11):
        user32.keybd_event(vk, user32.MapVirtualKeyW(vk, 0), 2, 0)


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [("wVk", wt.WORD), ("wScan", wt.WORD), ("dwFlags", wt.DWORD),
                ("time", wt.DWORD), ("dwExtraInfo", ctypes.c_void_p)]


class INPUT(ctypes.Structure):
    class _U(ctypes.Union):
        _fields_ = [("ki", KEYBDINPUT), ("pad", ctypes.c_byte * 24)]
    _anonymous_ = ("u",)
    _fields_ = [("type", wt.DWORD), ("u", _U)]


def send_unicode(ch):
    down = INPUT(type=1)
    down.ki = KEYBDINPUT(0, ord(ch), 0x0004, 0, None)
    up = INPUT(type=1)
    up.ki = KEYBDINPUT(0, ord(ch), 0x0004 | 0x0002, 0, None)
    user32.SendInput(2, ctypes.byref(down), ctypes.sizeof(INPUT))


def send_vk(vk, shift=False):
    events = []
    if shift:
        events.append(INPUT(type=1, ki=KEYBDINPUT(0x10, 0, 0, 0, None)))
    events.append(INPUT(type=1, ki=KEYBDINPUT(vk, 0, 0, 0, None)))
    events.append(INPUT(type=1, ki=KEYBDINPUT(vk, 0, 2, 0, None)))
    if shift:
        events.append(INPUT(type=1, ki=KEYBDINPUT(0x10, 0, 2, 0, None)))
    arr = (INPUT * len(events))(*events)
    user32.SendInput(len(events), arr, ctypes.sizeof(INPUT))


def type_text(text):
    for ch in text:
        if ord(ch) > 0x7E:
            # 中文等字符 VkKeyScanW 拿不到键位，直接以 UNICODE 扫描码注入
            send_unicode(ch)
            time.sleep(0.03)
            continue
        packed = user32.VkKeyScanW(ord(ch)) & 0xFFFF
        if packed == 0xFFFF:
            send_unicode(ch)
        else:
            vk = packed & 0xFF
            send_vk(vk, bool((packed >> 8) & 1))
        time.sleep(0.03)


def force_foreground(hwnd):
    fg = user32.GetForegroundWindow()
    tid_fg = user32.GetWindowThreadProcessId(fg, None)
    tid_me = kernel32.GetCurrentThreadId()
    if tid_fg:
        user32.AttachThreadInput(tid_me, tid_fg, True)
    user32.ShowWindow(hwnd, 9)
    user32.BringWindowToTop(hwnd)
    user32.SetForegroundWindow(hwnd)
    user32.SetFocus(hwnd)
    if tid_fg:
        user32.AttachThreadInput(tid_me, tid_fg, False)


def vk_event(vk, up=False):
    scan = user32.MapVirtualKeyW(vk, 0)
    user32.keybd_event(vk, scan, 2 if up else 0, 0)


def press_enter():
    vk_event(0x0D)
    time.sleep(0.05)
    vk_event(0x0D, True)


user32.OpenClipboard.argtypes = [wt.HWND]
user32.SetClipboardData.argtypes = [wt.UINT, wt.HANDLE]
user32.SetClipboardData.restype = wt.HANDLE
kernel32 = ctypes.windll.kernel32
kernel32.GlobalAlloc.argtypes = [wt.UINT, ctypes.c_size_t]
kernel32.GlobalAlloc.restype = ctypes.c_void_p
kernel32.GlobalLock.argtypes = [ctypes.c_void_p]
kernel32.GlobalLock.restype = ctypes.c_void_p
kernel32.GlobalUnlock.argtypes = [ctypes.c_void_p]


def set_clipboard(text):
    payload = (text + "\0").encode("utf-16-le")
    user32.OpenClipboard(None)
    user32.EmptyClipboard()
    handle = kernel32.GlobalAlloc(0x0042, len(payload))
    ptr = kernel32.GlobalLock(handle)
    ctypes.memmove(ptr, payload, len(payload))
    kernel32.GlobalUnlock(handle)
    user32.SetClipboardData(13, handle)
    user32.CloseClipboard()


def ctrl_v():
    vk_event(0x11)
    vk_event(0x56)
    time.sleep(0.06)
    vk_event(0x56, True)
    vk_event(0x11, True)


def main():
    prefix = sys.argv[1]
    wait = float(sys.argv[2]) if len(sys.argv) > 2 else 10
    pos = sys.argv[3]
    steps = sys.argv[4] if len(sys.argv) > 4 else ""

    subprocess.run(["taskkill", "/F", "/IM", "EasyNotebook.exe"], capture_output=True)
    time.sleep(1)
    proc = subprocess.Popen([EXE])
    time.sleep(wait)

    wins = visible_windows(proc.pid)
    print("windows:", [(w["w"], w["h"], w["x"], w["y"]) for w in wins])

    widget = next(
        (w for w in sorted(wins, key=lambda w: w["w"] * w["h"])
         if w["h"] >= 400 and w["w"] >= 300 and w["w"] * w["h"] < 1_200_000),
        None)
    if widget:
        grab(widget["x"], widget["y"], widget["w"], widget["h"], prefix + "-widget.png")
        print("widget saved", widget["w"], widget["h"])

    hwnd = 0
    for _ in range(4):
        hotkey_main()
        time.sleep(2.2)
        wins = visible_windows(proc.pid)
        print("windows now:", [(w["w"], w["h"], w["x"], w["y"]) for w in wins])
        cand = max((w for w in wins if w["w"] > 900 and w["h"] > 600),
                   key=lambda w: w["w"] * w["h"], default=None)
        if cand:
            hwnd = cand["hwnd"]
            break
    if not hwnd:
        print("no main window")
        return

    px, py = (int(v) for v in pos.split(","))
    user32.SetWindowPos(hwnd, 0, px, py, 0, 0, 0x0001 | 0x0010)
    force_foreground(hwnd)
    time.sleep(0.8)

    cx, cy, cw, ch = client_rect(hwnd)
    print("client", cx, cy, cw, ch)
    grab(cx, cy, cw, ch, prefix + "_0.png")

    idx = 0
    for step in [s for s in steps.split(";") if s.strip()]:
        idx += 1
        parts = step.split(":", 1)
        cmd = parts[0]
        arg = parts[1] if len(parts) > 1 else ""
        if cmd == "cclick":
            rx, ry = (float(v) for v in arg.split(","))
            force_foreground(hwnd)
            time.sleep(0.15)
            click(cx + int(cw * rx), cy + int(ch * ry))
        if cmd == "clickinput":
            raw, iw, ih = capture_rows(cx, cy, cw, ch)
            pair = find_input_box(raw, iw, ih)
            if pair:
                yy = cy + int((pair[0] + pair[1]) / 2)
                force_foreground(hwnd)
                time.sleep(0.15)
                click(cx + int(cw * 0.45), yy)
                print("input box", pair, "click y", yy)
            else:
                print("input box not found")
        elif cmd == "ctrlj":
            force_foreground(hwnd)
            time.sleep(0.2)
            hotkey_ctrl_j()
        elif cmd == "mainkey":
            force_foreground(hwnd)
            time.sleep(0.2)
            hotkey_main()
        elif cmd == "type":
            force_foreground(hwnd)
            time.sleep(0.2)
            type_text(arg)
        elif cmd == "enter":
            press_enter()
        elif cmd == "paste":
            force_foreground(hwnd)
            time.sleep(0.2)
            set_clipboard(arg)
            time.sleep(0.2)
            ctrl_v()
        elif cmd == "pastefile":
            force_foreground(hwnd)
            time.sleep(0.2)
            with open(arg, encoding="utf-8") as f:
                set_clipboard(f.read().strip())
            time.sleep(0.2)
            ctrl_v()
        elif cmd == "wheel":
            force_foreground(hwnd)
            user32.SetCursorPos(cx + int(cw * 0.5), cy + int(ch * 0.5))
            time.sleep(0.15)
            user32.mouse_event(0x0800, 0, 0, int(arg), 0)
        elif cmd == "wheelat":
            wx, wy, delta = arg.split(",")
            force_foreground(hwnd)
            user32.SetCursorPos(cx + int(cw * float(wx)), cy + int(ch * float(wy)))
            time.sleep(0.15)
            user32.mouse_event(0x0800, 0, 0, int(delta), 0)
        elif cmd == "wait":
            pass
        time.sleep(int(arg) / 1000 if cmd == "wait" else 0.4)
        grab(cx, cy, cw, ch, f"{prefix}_{idx}.png")
        print("step", idx, cmd, arg)


if __name__ == "__main__":
    main()
