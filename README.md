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
- **Widżety**: zegar, kalendarz, CPU, RAM, pogoda (Open-Meteo) i kosz.
- **Kilka docków** na dowolnych krawędziach i monitorach, autoukrywanie, rezerwowanie krawędzi ekranu (AppBar).
- **Tryb gry**: dock chowa się przy grach pełnoekranowych.
- **Skróty** Ctrl+Alt+1…9/0 uruchamiają ikony z docka.
- **Lekki**: ok. 1% CPU w spoczynku.

![Dock w spoczynku](docs/dock-idle.png)

Okno ustawień w stylu macOS (podąża za jasnym lub ciemnym motywem Windows):

![Okno ustawień](docs/settings.png)

Ikony pogody (dzień i noc):

![Ikony pogody](docs/weather.png)

## Budowanie ze źródeł

```powershell
dotnet build src/NovaDock/NovaDock.csproj -c Release
```

Instalator: opublikuj NovaDock do folderu, spakuj go jako `src/NovaDockSetup/payload.zip` i opublikuj instalator:

```powershell
dotnet publish src/NovaDock/NovaDock.csproj -c Release -r win-x64 --self-contained false -o out/payload
Compress-Archive out/payload/* src/NovaDockSetup/payload.zip -Force
dotnet publish src/NovaDockSetup/NovaDockSetup.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o out/setup
```

Instalator ma też tryby `--silent` i `--uninstall [--silent]`.

---

Ikony widoczne na zrzutach ekranu pochodzą z zestawów innych autorów i nie są częścią NovaDock.
