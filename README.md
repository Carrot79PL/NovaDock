<img src="docs/icon.png" width="128" alt="Ikona NovaDock">

# NovaDock

Darmowy dock dla Windows 11 w stylu macOS: zamiennik ObjectDock, który nie gubi ustawień.

![NovaDock z powiększeniem pod kursorem](docs/dock-hover.png)

## Pobierz

**[NovaDockSetup.exe – najnowsza wersja](../../releases/latest)**

Instalator działa bez uprawnień administratora i instaluje program tylko dla bieżącego użytkownika
(`%LOCALAPPDATA%\Programs\NovaDock`). Dodaje skrót w menu Start, opcjonalnie na pulpicie, wpis w
Ustawienia → Aplikacje i autostart. Odinstalowanie zostawia ustawienia i motywy.

Wymagania: Windows 10/11 x64 i [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

## Funkcje

- **Ustawienia, które się nie gubią**: atomowy zapis `settings.json`, 30 rotowanych kopii zapasowych i automatyczne przywracanie.
- **Fala powiększenia** pod kursorem, przeciąganie do zmiany kolejności lub usunięcia, upuszczanie plików, folderów i linków.
- **Ikony** PNG, ICO, SVG, WebP oraz z plików EXE i skrótów.
- **Wygląd Liquid Glass** (jasny i ciemny), tło jednolite, gradient, obraz albo brak. Motywy można eksportować i importować.
- **Okna**: podglądy DWM, kliknięcie przełącza lub minimalizuje, środkowy przycisk otwiera nową instancję.
- **Stosy folderów**, separatory i odstępy.
- **Widżety**: zegar, kalendarz, CPU, RAM, pogoda (Open-Meteo), kosz i baterie urządzeń.
- **Kilka docków** na dowolnych krawędziach i monitorach, autoukrywanie, rezerwowanie krawędzi ekranu (AppBar).
- **Monitor aktywności** (Ctrl+Shift+Esc): procesy, procesor, pamięć, dysk i sieć, z wykresami i kończeniem programów.
- **Alt+Tab i Alt+F4** w stylu macOS: duże ikony okien na szkle, a zamykane okno wraca do swojej ikony.
- **Tryb gry**: dock chowa się przy grach pełnoekranowych, a NovaDock oddaje na ten czas pamięć i kartę graficzną. Do gry i z gry prowadzi krótkie przejście przez czerń (można je wyłączyć).
- **Skróty** Ctrl+Alt+1…9/0 uruchamiają ikony z docka.
- **Otwarte programy** bez własnej ikony pokazują się na końcu docka, obok nich przycisk Start.
- **Własne menu Start** ze szkła: wyrasta z ikony w docku i do niej wraca, ma wyszukiwarkę i listę programów. Otwiera je też sam klawisz Windows; skróty typu Win+E działają jak w Windows.
- **Lekki**: ok. 1% CPU w spoczynku.
- **Druga kopia ustawień** w wybranym folderze lub w OneDrive.

### Pulpit, wyspa i pliki (od wersji 1.2)

Wszystko jest domyślnie wyłączone. Włącza się to w Ustawieniach, na stronie „Pulpit, wyspa i pliki”.

- **Wyspa** u góry ekranu: w spoczynku niewidoczna, wysuwa się tylko przy zdarzeniu (powiadomienie Windows, start utworu, głośność, zakończone pobieranie, podłączony lub rozładowany pad, koniec minutnika). W grach pełnoekranowych się nie pokazuje.
- **Animowany pulpit** z prawdziwymi plikami z pulpitu Windows: foldery, archiwa, kosz i dokumenty w stylu macOS Tahoe otwierają się pod kursorem, programy i skróty są kafelkami macOS. Do tego sprężyste przeciąganie i stosy według rodzaju.
- **Animowana tapeta**: sieć świecących punktów z głębią ostrości, rysowana przez kartę graficzną pod ikonami NovaDock albo Windows. Ma regulowaną prędkość, zatrzymuje się pod zmaksymalizowanym oknem i znika na czas gry.
- **Okna programów jak w macOS**: ten sam pasek z kolorowymi przyciskami zawsze po lewej. Programy, które mają w pasku karty lub wyszukiwarkę (przeglądarki), dostają go nad oknem w swoim kolorze. Działa z zewnątrz, niczego nie wstrzykuje do programów i omija gry. Okna uruchomione jako administrator zostają bez zmian.
- **Nova Files**: przezroczyste okno plików w stylu macOS: pływający pasek boczny, strona startowa z widżetami, niebieskie foldery, karty, wyszukiwanie, panel informacji, szybki podgląd (spacja) i zwykłe menu Windows. Kolejne okna układają się w schodki, a suwak zmienia wielkość ikon w każdym folderze (najmniejsza to lista ze szczegółami), a folder ją zapamiętuje. Obraz lub film można jednym kliknięciem ustawić jako tło pulpitu, a pliki ukryte pokazuje Ctrl+H.
- **Górna belka**: nazwa programu, jednokolorowe ikony zasobnika, sieć, Bluetooth, głośność oraz data i godzina z sekundami. Pasek zadań Windows może być wtedy ukryty.
- **Animacje okien**: okno folderu lub programu wyrasta z klikniętej ikony (na pulpicie, w folderze lub w docku), i wraca do niej przy zamykaniu, a przy minimalizacji spływa do docka jak w macOS („dżin”). Ruch rysuje karta graficzna z pełną częstotliwością monitora. Gry są pomijane.
- **Szkło w zwykłych oknach**: programy ze standardowym paskiem tytułu stają się lekko przezroczyste, z rozmytym tłem pod spodem. Programy wideo, 3D, gry i okna administratora zostają bez zmian.
- **Terminal Windows**: kolorowe przyciski, szkło i kolory w stylu macOS. Twoje ustawienia terminala nie są zmieniane i zawsze mają pierwszeństwo.
- **Okno postępu** kopiowania, przenoszenia i usuwania w stylu macOS, z pauzą i anulowaniem, dla operacji z Nova Files i z pulpitu.
- **Ekran startowy**: po zalogowaniu zasłania Eksplorator, dopóki pulpit, belka i dok nie są gotowe. Kliknięcie lub Esc zamyka go wcześniej.
- **Czcionka Inter** w całym NovaDock, a na życzenie także w miejsce Segoe UI w Windows (wymaga zgody administratora i restartu, da się cofnąć).
- **Zamiana Eksploratora**: jednym przełącznikiem Win+E i zwykłe foldery otwierają się w Nova Files. Działa, dopóki działa NovaDock, i niczego nie zmienia w rejestrze. Panel sterowania, archiwa ZIP, telefony i miejsca sieciowe zostają w Windows.
- **Baterie** pada, myszy i innych urządzeń w docku i jako krótkie powiadomienie wyspy: DS4Windows, pady XInput, Logitech (odbiornik Bolt), Bluetooth i laptop.
- **Przezroczysty Eksplorator Windows** bez wstrzykiwania czegokolwiek do systemu.

![Własne menu Start](docs/start.png)

![Zdarzenia na wyspie](docs/island.png)

![Animowane ikony](docs/icons.png)

![Dock w spoczynku](docs/dock-idle.png)

Okno ustawień w stylu macOS (podąża za jasnym lub ciemnym motywem Windows):

![Okno ustawień](docs/settings.png)

Ikony pogody (dzień i noc):

![Ikony pogody](docs/weather.png)

## Budowanie ze źródeł

```powershell
dotnet build src/NovaDock/NovaDock.csproj -c Release
```

Ekran startowy to osobny mały program w C++: `src/NovaDock/Start/build.cmd` tworzy `NovaStart.exe` (potrzebne narzędzia C++ z Visual Studio).

Instalator: opublikuj NovaDock do folderu, spakuj go jako `src/NovaDockSetup/payload.zip` i opublikuj instalator:

```powershell
dotnet publish src/NovaDock/NovaDock.csproj -c Release -r win-x64 --self-contained false -o out/payload
Compress-Archive out/payload/* src/NovaDockSetup/payload.zip -Force
dotnet publish src/NovaDockSetup/NovaDockSetup.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o out/setup
```

Instalator ma też tryby `--silent` i `--uninstall [--silent]`.

---

Ikony widoczne na zrzutach ekranu pochodzą z zestawów innych autorów i nie są częścią NovaDock.

Ikony folderów, dokumentów, dysków i programów pochodzą z [MacTahoe icon theme](https://github.com/vinceliuice/MacTahoe-icon-theme) (Vince Liuice, GPL-3.0). Śledzenie odtwarzanej muzyki jest oparte na projekcie Atoll (licencja MIT), kształt znaku na belce z Simple Icons (CC0). Apple i logo Apple są znakami towarowymi Apple Inc.; NovaDock nie jest powiązany z tą firmą. Pełna lista: [THIRD-PARTY.md](src/NovaDock/THIRD-PARTY.md).

## Licencja

NovaDock jest dostępny na licencji [GNU GPL 3.0](LICENSE): można go używać, zmieniać i udostępniać. Kto udostępnia innym program lub jego zmienioną wersję, robi to na tej samej licencji i razem z kodem źródłowym. Użyte w nim prace innych autorów zachowują swoje licencje, wymienione w [THIRD-PARTY.md](src/NovaDock/THIRD-PARTY.md).
