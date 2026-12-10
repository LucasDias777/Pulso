using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Pulso
{
    static class Nativo
    {
        public const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TRANSPARENT = 0x20;
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int ULW_ALPHA = 2;
        public const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
        public const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_HOTKEY = 0x312, WM_COPYDATA = 0x4A,
            WM_DPICHANGED = 0x2E0, WM_DISPLAYCHANGE = 0x7E, WM_SETTINGCHANGE = 0x1A, WM_NCHITTEST = 0x84, WM_MOUSELEAVE = 0x2A3;
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
        public const uint TME_LEAVE = 2;

        [StructLayout(LayoutKind.Sequential)] public struct PONTO { public int X, Y; public PONTO(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct TAMANHO { public int W, H; public TAMANHO(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        [StructLayout(LayoutKind.Sequential)] public struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PONTO pptDst, ref TAMANHO psize, IntPtr hdcSrc, ref PONTO pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(PONTO pt, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFOEX mi);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out PONTO p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int indice, IntPtr valor);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong32(IntPtr h, int indice, int valor);

        // Dá um dono à janela (GWL_HWNDPARENT): o Windows a mantém sempre na frente do dono
        public static void PorDono(IntPtr h, IntPtr dono)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(h, -8, dono);
            else SetWindowLong32(h, -8, dono.ToInt32());
        }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

        public const uint MONITOR_DEFAULTTONEAREST = 2;

        public static float EscalaDoMonitor(IntPtr hmon)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(hmon, 0, out x, out y) == 0 && x > 0) return x / 96f;
            }
            catch { }
            return 1f;
        }

        public static Rectangle Ret(RECT r) { return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }

        // ---------- canto arredondado das janelas sem moldura (Configurações e a janela da chave da API) ----------
        // No Windows 11 quem arredonda é o sistema: basta pedir (DWMWA_WINDOW_CORNER_PREFERENCE) e ele recorta e suaviza
        // a janela inteira. O Windows 10 não tem esse pedido e a janela saía reta; lá o canto é recortado aqui, na forma
        // da própria janela, com os mesmos 8 px do 11 (pedido do dono, 10/12/2026: arredondado nos dois).
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int atributo, ref int valor, int tamanho);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int largura, int altura);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr regiao, bool redesenhar);

        public const float RaioDoCanto = 8;   // o do Windows 11, em pontos a 100%

        // Pede o canto ao sistema. Verdadeiro = ele não arredonda (Windows 10) e o recorte fica por nossa conta
        public static bool CantoAMao(IntPtr h)
        {
            int redondo = 2, resposta;
            try { resposta = DwmSetWindowAttribute(h, 33, ref redondo, 4); } catch { resposta = -1; }
            return resposta != 0 || Environment.OSVersion.Version.Build < 22000;
        }

        // Recorta a janela com os cantos arredondados; chamar de novo a cada mudança de tamanho. O Windows fica dono da
        // região. O "+ 1" é porque a região não inclui a última coluna nem a última linha
        public static void RecortarCanto(IntPtr h, Size tamanho, int raio)
        {
            SetWindowRgn(h, CreateRoundRectRgn(0, 0, tamanho.Width + 1, tamanho.Height + 1, raio * 2, raio * 2), true);
        }
    }
}
