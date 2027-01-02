// The start screen of NovaDock: a black sheet with the sign and a thin bar, over Explorer while it builds its taskbar and icons.
// Plain Win32, because it has to be there before Explorer draws anything; the dock itself needs seconds to load after a cold start.
// It ends when the dock says it is up (the event NovaDock.Up), and in any case after a click, Esc, 45 s, or 20 s without a dock.
#pragma warning(disable: 4305)
#define UNICODE
#define NOMINMAX
#include <windows.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cwchar>
#include <string>
namespace Gdiplus { using std::min; using std::max; }
#include <gdiplus.h>
#include <dwmapi.h>
#include <shellapi.h>
using namespace Gdiplus;

static const float A[] = { 12.15, 6.9, 12.06, 6.89, 11.97, 6.88, 11.87, 6.87, 11.77, 6.85, 11.67, 6.83, 11.57, 6.8, 11.35, 6.73, 11.12, 6.65, 10.89, 6.56, 10.65, 6.46, 10.4, 6.36, 10.14, 6.26, 9.87, 6.17, 9.6, 6.08, 9.33, 6, 9.05, 5.94, 8.91, 5.91, 8.77, 5.89, 8.62, 5.87, 8.48, 5.86, 8.34, 5.86, 8.19, 5.86, 8, 5.86, 7.81, 5.87, 7.62, 5.89, 7.44, 5.92, 7.25, 5.95, 7.07, 5.99, 6.88, 6.03, 6.7, 6.08, 6.53, 6.14, 6.35, 6.2, 6.17, 6.27, 6, 6.34, 5.83, 6.42, 5.67, 6.5, 5.5, 6.59, 5.34, 6.69, 5.18, 6.79, 5.03, 6.89, 4.87, 7, 4.72, 7.12, 4.58, 7.24, 4.44, 7.37, 4.3, 7.5, 4.16, 7.63, 4.03, 7.77, 3.9, 7.91, 3.66, 8.22, 3.55, 8.37, 3.44, 8.53, 3.33, 8.7, 3.23, 8.87, 3.13, 9.04, 3.04, 9.22, 2.96, 9.4, 2.88, 9.58, 2.8, 9.76, 2.73, 9.95, 2.66, 10.13, 2.6, 10.32, 2.55, 10.51, 2.5, 10.71, 2.45, 10.9, 2.41, 11.09, 2.37, 11.29, 2.34, 11.49, 2.28, 11.89, 2.25, 12.29, 2.23, 12.7, 2.23, 13.11, 2.24, 13.52, 2.26, 13.94, 2.3, 14.35, 2.36, 14.76, 2.42, 15.17, 2.5, 15.58, 2.59, 15.99, 2.69, 16.39, 2.8, 16.79, 2.93, 17.18, 3.06, 17.57, 3.2, 17.95, 3.34, 18.33, 3.5, 18.69, 3.66, 19.05, 3.83, 19.4, 4.01, 19.73, 4.18, 20.06, 4.37, 20.37, 4.56, 20.67, 4.75, 20.96, 4.94, 21.23, 5.14, 21.51, 5.34, 21.78, 5.55, 22.06, 5.76, 22.32, 5.98, 22.57, 6.2, 22.82, 6.43, 23.04, 6.55, 23.15, 6.67, 23.25, 6.79, 23.35, 6.91, 23.44, 7.04, 23.53, 7.16, 23.61, 7.29, 23.68, 7.42, 23.75, 7.56, 23.81, 7.69, 23.86, 7.83, 23.91, 7.97, 23.94, 8.11, 23.97, 8.25, 23.99, 8.39, 24, 8.54, 24, 8.68, 23.99, 8.82, 23.98, 8.95, 23.96, 9.07, 23.94, 9.31, 23.88, 9.54, 23.82, 9.76, 23.74, 9.97, 23.66, 10.39, 23.48, 10.6, 23.39, 10.82, 23.31, 11.05, 23.23, 11.3, 23.16, 11.43, 23.13, 11.56, 23.1, 11.7, 23.07, 11.84, 23.05, 11.99, 23.03, 12.15, 23.02, 12.31, 23.01, 12.48, 23.01, 12.64, 23.01, 12.81, 23.02, 12.96, 23.04, 13.11, 23.05, 13.25, 23.08, 13.38, 23.1, 13.52, 23.13, 13.64, 23.17, 13.88, 23.24, 14.11, 23.32, 14.33, 23.41, 14.54, 23.5, 14.75, 23.59, 14.96, 23.68, 15.17, 23.76, 15.4, 23.83, 15.63, 23.89, 15.75, 23.91, 15.88, 23.93, 16.01, 23.95, 16.15, 23.96, 16.29, 23.96, 16.44, 23.96, 16.59, 23.95, 16.74, 23.94, 16.88, 23.92, 17.02, 23.89, 17.16, 23.85, 17.3, 23.8, 17.43, 23.75, 17.56, 23.69, 17.69, 23.63, 17.81, 23.56, 17.94, 23.48, 18.06, 23.4, 18.17, 23.32, 18.29, 23.22, 18.4, 23.13, 18.51, 23.03, 18.73, 22.81, 18.94, 22.58, 19.15, 22.34, 19.35, 22.09, 19.54, 21.83, 19.74, 21.56, 20.11, 21.01, 20.32, 20.7, 20.52, 20.38, 20.69, 20.08, 20.86, 19.78, 21.01, 19.49, 21.14, 19.21, 21.26, 18.95, 21.32, 18.83, 21.37, 18.71, 21.42, 18.59, 21.46, 18.48, 21.5, 18.37, 21.54, 18.27, 21.58, 18.18, 21.61, 18.09, 21.64, 18.01, 21.67, 17.93, 21.69, 17.86, 21.71, 17.8, 21.73, 17.75, 21.74, 17.7, 21.76, 17.66, 21.76, 17.63, 21.77, 17.61, 21.77, 17.6, 21.77, 17.6, 21.76, 17.59, 21.73, 17.58, 21.69, 17.56, 21.63, 17.53, 21.55, 17.5, 21.47, 17.46, 21.37, 17.4, 21.26, 17.34, 21.14, 17.28, 21.02, 17.2, 20.89, 17.11, 20.75, 17.01, 20.61, 16.91, 20.46, 16.79, 20.31, 16.66, 20.16, 16.53, 20.02, 16.38, 19.87, 16.22, 19.72, 16.05, 19.58, 15.87, 19.44, 15.68, 19.31, 15.48, 19.19, 15.26, 19.07, 15.03, 18.96, 14.79, 18.86, 14.54, 18.78, 14.27, 18.7, 13.99, 18.64, 13.7, 18.6, 13.39, 18.57, 13.07, 18.56, 12.91, 18.56, 12.74, 18.56, 12.46, 18.58, 12.19, 18.61, 11.93, 18.65, 11.67, 18.71, 11.43, 18.77, 11.2, 18.85, 10.97, 18.93, 10.75, 19.02, 10.55, 19.12, 10.35, 19.23, 10.16, 19.33, 9.98, 19.45, 9.81, 19.56, 9.64, 19.68, 9.49, 19.8, 9.34, 19.92, 9.21, 20.04, 9.08, 20.16, 8.96, 20.27, 8.85, 20.38, 8.75, 20.49, 8.65, 20.6, 8.57, 20.69, 8.49, 20.78, 8.43, 20.87, 8.37, 20.94, 8.31, 21.01, 8.27, 21.06, 8.24, 21.1, 8.21, 21.13, 8.19, 21.15, 8.18, 21.02, 7.99, 20.88, 7.81, 20.73, 7.64, 20.58, 7.48, 20.43, 7.33, 20.28, 7.19, 20.13, 7.06, 19.97, 6.94, 19.81, 6.82, 19.66, 6.71, 19.5, 6.62, 19.34, 6.52, 19.18, 6.44, 19.02, 6.36, 18.86, 6.29, 18.71, 6.23, 18.56, 6.17, 18.4, 6.12, 18.26, 6.07, 18.11, 6.03, 17.97, 5.99, 17.83, 5.96, 17.7, 5.93, 17.57, 5.9, 17.45, 5.88, 17.33, 5.86, 17.22, 5.85, 17.11, 5.84, 17.01, 5.83, 16.92, 5.82, 16.84, 5.81, 16.76, 5.8, 16.58, 5.79, 16.39, 5.79, 16.21, 5.8, 16.03, 5.81, 15.85, 5.82, 15.67, 5.85, 15.5, 5.88, 15.33, 5.91, 14.99, 5.99, 14.67, 6.08, 14.36, 6.18, 14.06, 6.29, 13.77, 6.4, 13.49, 6.51, 13.23, 6.61, 12.99, 6.7, 12.75, 6.78, 12.64, 6.81, 12.54, 6.84, 12.43, 6.86, 12.34, 6.88, 12.24, 6.89, 12.15, 6.89, 12.15, 6.9  };
static const float B[] = { 15.53, 3.83, 15.68, 3.64, 15.83, 3.43, 15.97, 3.22, 16.1, 3, 16.22, 2.78, 16.34, 2.54, 16.44, 2.31, 16.53, 2.06, 16.61, 1.81, 16.67, 1.56, 16.72, 1.31, 16.76, 1.05, 16.79, 0.79, 16.8, 0.53, 16.8, 0.26, 16.77, 0, 16.55, 0.02, 16.31, 0.05, 16.08, 0.1, 15.84, 0.16, 15.6, 0.24, 15.36, 0.33, 15.12, 0.43, 14.88, 0.55, 14.65, 0.67, 14.42, 0.81, 14.2, 0.96, 13.99, 1.11, 13.79, 1.28, 13.6, 1.45, 13.41, 1.63, 13.24, 1.82, 13.1, 1.99, 12.96, 2.18, 12.82, 2.38, 12.69, 2.58, 12.57, 2.8, 12.45, 3.02, 12.34, 3.26, 12.25, 3.5, 12.16, 3.74, 12.09, 3.99, 12.03, 4.24, 11.98, 4.5, 11.95, 4.76, 11.94, 5.01, 11.94, 5.14, 11.95, 5.27, 11.96, 5.4, 11.97, 5.53, 12.1, 5.54, 12.22, 5.54, 12.35, 5.54, 12.47, 5.53, 12.6, 5.52, 12.72, 5.5, 12.85, 5.48, 12.97, 5.45, 13.22, 5.39, 13.46, 5.31, 13.7, 5.21, 13.93, 5.1, 14.16, 4.98, 14.38, 4.84, 14.6, 4.7, 14.81, 4.54, 15, 4.37, 15.19, 4.2, 15.36, 4.02, 15.53, 3.83  };
static bool over, only; static const char* why = "ready"; static float part, goal = .05f; static RECT prim, all; static float k = 1; static ULONGLONG born; static std::string notes;

static double Since() { FILETIME f; GetSystemTimePreciseAsFileTime(&f); return ((((ULONGLONG)f.dwHighDateTime << 32) | f.dwLowDateTime) - born) / 1e4; } // ms since this process was made
static void Note(const char* what) { char b[160]; sprintf_s(b, "%7.0f ms  %s\r\n", Since(), what); notes += b; }
static RectF Bar() { float cx = (prim.left + prim.right) / 2.f - all.left, cy = (prim.top + prim.bottom) / 2.f - all.top; return { cx - 110 * k, cy + 110 * k, 220 * k, 6 * k }; }
static void Pill(Graphics& g, RectF r, Color c) { GraphicsPath p; p.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180); p.AddArc(r.X + r.Width - r.Height, r.Y, r.Height, r.Height, 270, 180); p.CloseFigure(); SolidBrush b(c); g.FillPath(&b, &p); }
static void Figure(GraphicsPath& p, const float* f, int n, float x, float y, float s) { PointF q[400]; for (int i = 0; i < n / 2; i++) q[i] = { x + (f[2 * i] - 12) * s / 24, y + (f[2 * i + 1] - 12) * s / 24 }; p.AddPolygon(q, n / 2); }
static void Draw(HDC to, const RECT& d)
{
    int w = d.right - d.left, h = d.bottom - d.top; if (w <= 0 || h <= 0) return; RectF b = Bar(); float cx = b.X + b.Width / 2, cy = b.Y - 140 * k;
    Bitmap m(w, h, PixelFormat32bppPARGB); { Graphics g(&m); g.Clear(Color(0, 0, 0)); g.SetSmoothingMode(SmoothingModeAntiAlias); g.TranslateTransform((float)-d.left, (float)-d.top);
      GraphicsPath p; Figure(p, A, _countof(A), cx, cy, 120 * k); Figure(p, B, _countof(B), cx, cy, 120 * k); SolidBrush s(Color(245, 245, 247)); g.FillPath(&s, &p);
      if (only) b.Width = 0; else Pill(g, b, Color(62, 62, 66)); if (!only) { b.Width = std::max(b.Height, b.Width * part); Pill(g, b, Color(240, 240, 242)); } }
    Graphics o(to); o.SetCompositingMode(CompositingModeSourceCopy); o.DrawImage(&m, (int)d.left, (int)d.top, w, h);
}
static bool canDraw;

static LRESULT CALLBACK Proc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    switch (m)
    {
    case WM_PAINT: { PAINTSTRUCT p; HDC dc = BeginPaint(h, &p); if (canDraw) { RectF b = Bar(); RECT s{ (LONG)(b.X - 8), (LONG)(b.Y - 230 * k), (LONG)(b.X + b.Width + 8), (LONG)(b.Y + b.Height + 8) }, d; if (IntersectRect(&d, &s, &p.rcPaint)) { Draw(dc, d); ExcludeClipRect(dc, d.left, d.top, d.right, d.bottom); } } FillRect(dc, &p.rcPaint, (HBRUSH)GetStockObject(BLACK_BRUSH)); EndPaint(h, &p); return 0; } // never black first and the bar after it: that flickers
    case WM_ERASEBKGND: return 1;
    case WM_SETCURSOR: SetCursor(nullptr); return 1;
    case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
    case WM_LBUTTONDOWN: case WM_RBUTTONDOWN: over = true; why = "click"; return 0;
    case WM_APP: { goal = std::max(goal, (float)w / 1000); char b[60]; sprintf_s(b, "the dock reports %d %%", (int)w / 10); Note(b); return 0; }
    case WM_ENDSESSION: if (!w) { over = true; why = "Windows stays on"; } return 0;
    case WM_CLOSE: over = true; why = "asked to close"; return 0;
    }
    return DefWindowProc(h, m, w, l);
}
static std::wstring Arg(const wchar_t* name) { int n; auto a = CommandLineToArgvW(GetCommandLineW(), &n); std::wstring r; for (int i = 1; i + 1 < n; i++) if (!wcscmp(a[i], name)) r = a[i + 1]; LocalFree(a); return r; }
static bool There(const wchar_t* name, bool mutex) { HANDLE e = mutex ? OpenMutexW(SYNCHRONIZE, 0, name) : OpenEventW(SYNCHRONIZE, 0, name); if (!e) return GetLastError() == ERROR_ACCESS_DENIED; CloseHandle(e); return true; }

int WINAPI wWinMain(HINSTANCE me, HINSTANCE, PWSTR, int)
{
    { FILETIME c, x; GetProcessTimes(GetCurrentProcess(), &c, &x, &x, &x); born = ((ULONGLONG)c.dwHighDateTime << 32) | c.dwLowDateTime; }
    if (wcsstr(GetCommandLineW(), L"--check")) return 0; // right after installing: a virus scanner that holds new programs back does it now, not at the next log-on
    bool down = wcsstr(GetCommandLineW(), L"--down"); // the computer is being turned off: black over what Windows shows meanwhile
    std::wstring test = Arg(L"--test"), up = test.empty() ? L"NovaDock.Up" : test, dir = Arg(L"--config-dir"); // a test uses a name of its own and waits for it
    if (dir.empty()) { wchar_t b[MAX_PATH]; if (!GetEnvironmentVariableW(L"APPDATA", b, MAX_PATH)) return 1; dir = std::wstring(b) + L"\\NovaDock"; }
    if (!down && There(up.c_str(), false) || FindWindowW(L"NovaDockCurtain", nullptr)) return 0; // the dock is running already
    { FILE* f; if (!_wfopen_s(&f, (dir + L"\\shell.json").c_str(), L"rb")) { static char b[1 << 16]; b[fread(b, 1, sizeof b - 1, f)] = 0; fclose(f); if (strstr(b, "\"Curtain\": false")) return 0; } }

    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); all.left = GetSystemMetrics(SM_XVIRTUALSCREEN); all.top = GetSystemMetrics(SM_YVIRTUALSCREEN); all.right = all.left + GetSystemMetrics(SM_CXVIRTUALSCREEN); all.bottom = all.top + GetSystemMetrics(SM_CYVIRTUALSCREEN);
    prim = { 0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN) }; k = std::max(1.f, prim.bottom / 1080.f);
    WNDCLASSW c{}; c.lpfnWndProc = Proc; c.hInstance = me; c.lpszClassName = L"NovaDockCurtain"; c.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH); RegisterClassW(&c);
    HWND h = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED, c.lpszClassName, L"NovaDock", WS_POPUP, all.left, all.top, all.right - all.left, all.bottom - all.top, nullptr, nullptr, me, nullptr); if (!h) return 2;
    SetPropW(h, L"NovaDock.Shell", (HANDLE)1); SetLayeredWindowAttributes(h, 0, down ? 0 : 255, LWA_ALPHA); only = down; bool bar = FindWindowW(L"Shell_TrayWnd", nullptr), dock = false; ShowWindow(h, SW_SHOWNOACTIVATE); UpdateWindow(h); DwmFlush(); Note(bar ? "black on the screen (the taskbar of Windows was there already)" : "black on the screen, before the taskbar of Windows");
    ULONG_PTR t; GdiplusStartupInput in; GdiplusStartup(&t, &in, nullptr); canDraw = true; InvalidateRect(h, nullptr, 0); UpdateWindow(h); Note("sign drawn");

    double last = Since(), first = last, check = 0, limit = down ? 9000 : 45000;
    while (true)
    {
        MSG m; while (PeekMessage(&m, nullptr, 0, 0, PM_REMOVE)) DispatchMessage(&m); MsgWaitForMultipleObjects(0, nullptr, 0, 12, QS_ALLINPUT); double now = Since(), dt = (now - last) / 1000; last = now;
        if (!over && (GetAsyncKeyState(VK_ESCAPE) & 0x8000)) { over = true; why = "Esc"; }
        if (!over && now > check)
        {
            check = now + 80; if (!bar && FindWindowW(L"Shell_TrayWnd", nullptr)) { bar = true; Note("the taskbar of Windows came up"); } if (!dock && There(L"NovaDock.SingleInstance", true)) { dock = true; Note("the dock runs"); }
            if (!down && There(up.c_str(), false)) over = true; else if (now > limit) { over = true; why = "too long"; } else if (now > 20000 && !dock && test.empty() && !down) { over = true; why = "no dock"; }
            SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else if (GetWindow(h, GW_HWNDPREV)) SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); // above whatever has just come up
        float to = over ? 1.f : std::min(.96f, goal + (.9f - goal) * (1 - std::exp(-(float)now / 9000))), was = part; part += (to - part) * (float)std::min(1., dt * (over ? 14 : 3));
        if (std::fabs(part - was) > .0005f) { RectF b = Bar(); RECT r{ (LONG)b.X - 4, (LONG)b.Y - 4, (LONG)(b.X + b.Width) + 4, (LONG)(b.Y + b.Height) + 4 }; InvalidateRect(h, &r, 0); }
        if (down && !over) SetLayeredWindowAttributes(h, 0, (BYTE)std::min(255., now - first), LWA_ALPHA);
        if (over && (part > .985f || down)) break;
    }
    Note(why); double s = Since(); while (Since() - s < 420) { double x = 1 - (Since() - s) / 420; SetLayeredWindowAttributes(h, 0, (BYTE)(255 * std::clamp(x * x * (3 - 2 * x), 0., 1.)), LWA_ALPHA); MSG m; while (PeekMessage(&m, nullptr, 0, 0, PM_REMOVE)) DispatchMessage(&m); DwmFlush(); }
    DestroyWindow(h); if (down) return 0; Note("gone"); SYSTEMTIME d; GetLocalTime(&d); char b[80]; sprintf_s(b, "start screen, %04d-%02d-%02d %02d:%02d:%02d\r\n", d.wYear, d.wMonth, d.wDay, d.wHour, d.wMinute, d.wSecond);
    FILE* f; if (!_wfopen_s(&f, (dir + L"\\start.log").c_str(), L"wb")) { fputs(b, f); fputs(notes.c_str(), f); fclose(f); } return 0;
}
