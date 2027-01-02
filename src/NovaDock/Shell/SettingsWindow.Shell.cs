using System.Windows;
using System.Windows.Controls;

namespace NovaDock;

public partial class SettingsWindow
{
    public const int ShellPageIndex = 5;
    static ShellConfig Sh => ShellHost.Cfg;

    UIElement ShellPage()
    {
        void Sw(Panel q, string t, Func<bool> g, Action<bool> s) => Check(q, t, g, v => { s(v); ShellHost.Changed(); });
        void Sl(Panel q, string t, double a, double b, Func<double> g, Action<double> s, string u, double step = 1) => Slider(q, t, a, b, g, v => { s(v); ShellHost.Changed(); }, u, step);
        var p = Page();
        Header(p, "Wyspa");
        Sw(p, "Wyspa: wysuwa się z góry tylko wtedy, gdy coś się dzieje", () => Sh.Island, v => Sh.Island = v);
        Sw(p, "Powiadomienia Windows", () => Sh.IslandToasts, v => Sh.IslandToasts = v);
        Sw(p, "Muzyka: start i zmiana utworu", () => Sh.IslandMusic, v => Sh.IslandMusic = v);
        Sw(p, "Zmiana głośności", () => Sh.IslandVolume, v => Sh.IslandVolume = v);
        Sw(p, "Zakończone pobierania z przeglądarki", () => Sh.IslandDownloads, v => Sh.IslandDownloads = v);
        Sw(p, "Pad lub mysz: połączenie, ładowanie, słaba bateria", () => Sh.IslandBattery, v => Sh.IslandBattery = v);
        Sl(p, "Wielkość", 80, 140, () => Sh.IslandScale * 100, v => Sh.IslandScale = v / 100, "%", 5);
        Sl(p, "Odstęp od góry", 0, 40, () => Sh.IslandTop, v => Sh.IslandTop = v, " px");
        Foot("W spoczynku wyspa jest zupełnie niewidoczna. Gdy się pokaże, kliknij ją, żeby rozwinąć odtwarzacz, minutnik i półkę. Kółko myszy nad wyspą zmienia głośność. Pliki upuszczone na wyspę trafiają na półkę, skąd przeciągniesz je dalej wszystkie naraz; same pliki zostają na swoim miejscu.");

        Header(p, "Górna belka i pasek Windows");
        Sw(p, "Górna belka jak w macOS: program, sieć, Bluetooth, głośność, zegar", () => Sh.MenuBar, v => Sh.MenuBar = v);
        Sw(p, "Jednokolorowe ikony programów z zasobnika na belce", () => Sh.BarTray, v => Sh.BarTray = v);
        Sw(p, "Ukryj pasek zadań Windows", () => Sh.HideTaskbar, v => Sh.HideTaskbar = v);
        Foot("Pasek Windows wraca sam po wyłączeniu tej opcji albo zamknięciu NovaDock. Które ikony programów widać na belce, wybierzesz w menu z jabłkiem: Ikony na belce. Zmiana ikon z zasobnika działa po ponownym włączeniu belki.");

        Header(p, "Czcionka");
        Check(p, "Czcionka w stylu Apple także w innych programach (zastępuje Segoe UI)", () => SystemFont.On, v => { if (v == SystemFont.On) return; bool ok = SystemFont.Ask(v); MessageBox.Show(this, ok ? "Gotowe. Zmianę zobaczysz po ponownym uruchomieniu komputera." : "Nie zmieniono czcionki: Windows nie dostał zgody administratora albo zapis się nie udał.", "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information); });
        Foot("NovaDock używa czcionki Inter, otwartej i najbliższej San Francisco. Zamiana w innych programach wymaga zgody administratora i ponownego uruchomienia; wyłączenie przywraca poprzednie ustawienie. Nowsze ekrany Windows, jak Ustawienia i menu Start, mają własną czcionkę i się nie zmienią.");

        Header(p, "Okna programów");
        Sw(p, "Wygląd macOS: kolorowe przyciski i tytuł na środku", () => Sh.Frames, v => Sh.Frames = v);
        Sw(p, "Animacje okien: otwieranie z doku, „dżin” przy minimalizacji, zamykanie", () => Sh.Motion, v => Sh.Motion = v);
        Sw(p, "Szkło w zwykłych oknach programów", () => Sh.GlassApps, v => Sh.GlassApps = v);
        Sl(p, "Krycie tych okien", 70, 98, () => Sh.GlassAppsOpacity, v => Sh.GlassAppsOpacity = v, "%", 2);
        Sw(p, "Terminal Windows: szkło i kolory jak w macOS (widać w nowych oknach terminala)", () => Sh.TerminalLook, v => Sh.TerminalLook = v);
        Sw(p, "Ekran startowy po zalogowaniu, dopóki wszystko nie będzie gotowe", () => Sh.Curtain, v => Sh.Curtain = v);
        Foot("Szkło dostają okna ze zwykłym paskiem tytułu Windows. Programy rysujące kartą graficzną (wideo, 3D, gry) i uruchomione jako administrator zostają bez zmian.");
        Foot("Działa z zewnątrz, niczego nie wstrzykuje do programów i omija gry. Programy z własnym paskiem tytułu, jak przeglądarki, zachowują swój układ; kolorowe przyciski zawsze są po lewej.");

        Header(p, "Pulpit");
        Sw(p, "Animowany pulpit NovaDock zamiast ikon Windows", () => Sh.Desktop, v => Sh.Desktop = v);
        Sw(p, "Układaj ikony w stosy według rodzaju", () => Sh.DeskStacks, v => Sh.DeskStacks = v);
        Sw(p, "Fala pod kursorem", () => Sh.DeskWave, v => Sh.DeskWave = v);
        Sl(p, "Wielkość ikon", 40, 128, () => Sh.DeskIcon, v => Sh.DeskIcon = v, " px", 4);
        Foot("Pokazuje te same pliki co pulpit Windows. Układ ikon zapamiętuje osobno, więc po wyłączeniu wraca dokładnie poprzedni pulpit.");

        Header(p, "Tapeta");
        Sw(p, "Animowana tapeta: sieć świecących punktów", () => Sh.Plexus, v => Sh.Plexus = v);
        Sl(p, "Prędkość ruchu", 25, 300, () => Sh.PlexusSpeed, v => Sh.PlexusSpeed = v, "%", 25);
        Foot("Rysuje ją karta graficzna, na każdym monitorze, pod ikonami NovaDock albo Windows. Zatrzymuje się, gdy zasłoni ją zmaksymalizowane okno, a na czas gry znika. Zwykła tapeta Windows zostaje pod spodem i wraca po wyłączeniu.");

        Header(p, "Animacje ikon");
        System.Windows.Threading.DispatcherTimer show = new() { Interval = TimeSpan.FromMilliseconds(900) }; show.Tick += (_, _) => { show.Stop(); IconShow.Tell(IconShow.Preview); };
        void Pick(string t, IconMove[] from, Func<string> g, Action<string> s) => Combo(p, t, IconMove.Choice(from), g, v => { s(v); ShellHost.Changed(); show.Stop(); show.Start(); });
        Pick("Odkrywanie ikon przy starcie", IconMove.In, () => Sh.IconsIn, v => Sh.IconsIn = v); Pick("Zakrywanie ikon przy zamykaniu", IconMove.Out, () => Sh.IconsOut, v => Sh.IconsOut = v);
        var demo = new Button { Content = "Pokaż na pulpicie i w doku", HorizontalAlignment = HorizontalAlignment.Left }; demo.Click += (_, _) => IconShow.Tell(IconShow.Preview); Add(demo);
        Foot("Po wybraniu animacja od razu pokazuje się na pulpicie i w doku. Zakrywanie działa przy zamykaniu NovaDock oraz przy wyłączaniu, ponownym uruchamianiu i wylogowaniu.");

        Header(p, "Pliki – Nova Files");
        Sw(p, "Używaj zamiast Eksploratora Windows (Win+E i wszystkie foldery)", () => Sh.FilesReplace, v => Sh.FilesReplace = v);
        Sw(p, "Otwieraj foldery z doku i pulpitu w Nova Files", () => Sh.FilesDefault, v => Sh.FilesDefault = v);
        Sw(p, "Animowane ikony: otwierające się foldery, archiwa, dokumenty (także na pulpicie)", () => Sh.FilesMacFolders, v => Sh.FilesMacFolders = v);
        Sw(p, "Panel informacji o pliku", () => Sh.FilesInfo, v => Sh.FilesInfo = v);
        Combo(p, "Rodzaj szkła", new[] { ("Clear", "Przejrzyste – jak w macOS"), ("Frosted", "Mleczne – akryl Windows"), ("Mica", "Mica – kolor z tapety") }, () => Sh.FilesGlass, v => { Sh.FilesGlass = v; ShellHost.Changed(); });
        Sl(p, "Krycie koloru na szkle", 0, 95, () => Sh.FilesTint, v => Sh.FilesTint = v, "%", 5);
        var open = new Button { Content = "Otwórz Nova Files", HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => FileOps.StartFiles("home:", ShellHost.Dir);
        Add(open);
        Foot("Zamiana Eksploratora działa, dopóki działa NovaDock, i niczego nie zmienia w systemie. Panel sterowania, archiwa ZIP, telefony i miejsca sieciowe nadal otwiera Windows. Zmiany wyglądu widać w nowo otwartych oknach.");

        Header(p, "Zwykły Eksplorator Windows");
        Sw(p, "Przezroczyste okna Eksploratora", () => Sh.ExplorerGlass, v => Sh.ExplorerGlass = v);
        Sl(p, "Krycie okna", 60, 98, () => Sh.ExplorerOpacity, v => Sh.ExplorerOpacity = v, "%");
        Foot("Działa z zewnątrz i niczego nie wstrzykuje do Windows, dlatego przezroczyste są całe okna, razem z tekstem.");
        return p;
    }
}
