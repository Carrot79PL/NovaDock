using System.Windows.Automation;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// The notification of Windows in the corner of the screen, unseen while the island shows the same one. How the window is found (its name in each language)
/// and made invisible follows TopNotify (GPL-3.0). It is hidden only while it is up, and comes back when the island has nothing to show for it or when it waits for an answer.
/// </summary>
static class WinToasts
{
    static readonly HashSet<string> Names = new() { "New notification", "Nuwe kennisgewing", "አዲስ ማሳወቂያ", "নতুন জাননী", "Yeni bildiriş", "Новае апавяшчэнне", "নতুন বিজ্ঞপ্তি", "Novo obavještenje", "Notificació nova", "ᎢᏤᎢ ᎧᏃᎮᏓ", "Hysbysiad newydd", "اعلان جدید", "Bagong notification", "Fógra nua", "Brath ùr", "નવી સૂચના", "नई अधिसूचना", "Նոր ծանուցում", "Ný tilkynning", "ახალი შეტყობინება", "Жаңа хабарландыру", "ការ​ជា​ន្ដេីង​ថ្មី", "ಹೊಸ ಪ್ರಕಟಣೆ", "नवी अधिसुचोवणी", "Nei Notifikatioun", "ການແຈ້ງເຕືອນໃໝ່", "Whakamōhiotanga hōu", "Ново известување", "പുതിയ അറിയിപ്പ്", "नवीन सूचना", "Pemberitahuan baharu", "Notifika ġdida", "नयाँ सूचना", "Nytt varsel", "ନୂତନ ବିଜ୍ଞପ୍ତି", "ਨਵੀਂ ਸੂਚਨਾ", "Musuq willana", "Njoftim i ri", "Ново обавјешчење", "Ново обавештење", "புதிய அறிவிப்பு", "కొత్త నోటిఫికేషన్", "Яңа белдерү", "يېڭى ئۇقتۇرۇش", "نئی اطلاع", "Yangi xabarnoma", "إعلام جديد", "Ново известие", "Nové oznámení", "Ny meddelelse", "Neue Benachrichtigung", "Νέα ειδοποίηση", "Nueva notificación", "Uus teatis", "Jakinarazpen berria", "Uusi ilmoitus", "Nouvelle notification", "Nova notificación", "הודעה חדשה", "Nova obavijesti", "Új értesítés", "Pemberitahuan baru", "Nuova notifica", "新しい通知", "새 알림", "Naujas pranešimas", "Jauns paziņojums", "Ny varsling", "Nieuwe melding", "Nowe powiadomienie", "Nova notificação", "Notificare nouă", "Новое уведомление", "Nové oznámenie", "Novo obvestilo", "Novo obaveštenje", "Nytt meddelande", "การแจ้งให้ทราบใหม่", "Yeni bildirim", "Нове сповіщення", "Thông báo mới", "新通知", "Notificación nueva", "Ny avisering", "Ny melding", "नई सूचना", "새로운 알림" };
    const int Unseen = 0x80020; // layered, and the mouse goes through
    static SN.WinEventProc cb; static Dispatcher own; static IntPtr up; static int turn; static long since;

    /// <summary>Asks the island: does it show the notification that is up now? Null = do not hide any.</summary>
    public static volatile Func<Task<bool>> Shown;
    /// <summary>The island has taken another one: the time of waiting begins again.</summary>
    public static void Taken() => Interlocked.Exchange(ref since, Environment.TickCount64);

    public static void Start()
    {
        if (own != null || ShellTest.On) return; using var ready = new ManualResetEventSlim();
        var t = new Thread(() => // its own thread: there are 0.14 s between the empty window and the picture in it
        {
            own = Dispatcher.CurrentDispatcher; cb = (_, e, h, obj, _, _, _) => { if (obj == 0 && h != IntPtr.Zero) { if (e == 0x8018) { if (Is(h)) _ = Up(h); } else if (h == up) Down(); } };
            var hook = SN.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, cb, 0, 0, 2); ready.Set(); Dispatcher.Run(); SN.UnhookWinEvent(hook);
        }) { IsBackground = true, Name = "toasts" }; t.SetApartmentState(ApartmentState.MTA); t.Start(); ready.Wait(2000);
    }
    static bool Is(IntPtr h) => SN.ClassOf(h) == "Windows.UI.Core.CoreWindow" && Names.Contains(OpenApps.Text(h));

    static async Task Up(IntPtr h)
    {
        var ask = Shown; if (ask == null) return; up = h; int my = ++turn; Taken(); See(h, false);
        try
        {
            bool ok = false; foreach (int wait in new[] { 60, 250, 600, 900 }) { await Task.Delay(wait); if (my != turn) return; if (ok = await ask()) break; }
            if (my != turn) return; if (!ok) { See(h, true); return; }
            while (true) // one that stays waits for an answer (a call, a reminder): its buttons are needed
            {
                await Task.Delay(500); if (my != turn) return; if (Environment.TickCount64 - Interlocked.Read(ref since) < 8000) continue;
                if (await Task.Run(() => Asks(h)) && my == turn) { See(h, true); return; }
                Taken();
            }
        }
        catch { if (my == turn) See(h, true); }
    }
    static void Down() { turn++; See(up, true); up = IntPtr.Zero; }
    static bool Asks(IntPtr h) { try { return AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "VerbButton")) != null; } catch { return true; } }

    static void See(IntPtr h, bool on)
    {
        int s = SN.GetWindowLong(h, SN.GWL_EXSTYLE); if (on == ((s & Unseen) != Unseen)) return;
        if (on) { SN.SetLayeredWindowAttributes(h, 0, 255, 2); SN.SetWindowLong(h, SN.GWL_EXSTYLE, s & ~Unseen); } else { SN.SetWindowLong(h, SN.GWL_EXSTYLE, s | Unseen); SN.SetLayeredWindowAttributes(h, 0, 0, 2); }
    }
    /// <summary>Gives the notifications of Windows back; also after a process that could not do it.</summary>
    public static void Restore()
    {
        Shown = null; turn++;
        for (var h = SN.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null); h != IntPtr.Zero; h = SN.FindWindowEx(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) if (Names.Contains(OpenApps.Text(h))) See(h, true);
    }
}
