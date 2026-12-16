# Corbie — Crow Substitution

[English](README.md) | **Polski**

> Obowiązującą i pełną wersją jest [README.md](README.md) (po angielsku). Ten dokument to skrócone tłumaczenie; szczegóły (budowanie, układ projektu, tabela testów) znajdziesz tylko tam.

**Corbie** zamienia kamerkę w Windows w efekt „zastąpienia krukami” w stylu anime: rozpadasz się na stado animowanych kruków 3D, kruki odlatują i w kadrze zostaje prawdziwy, pusty pokój, a pieczęć dłoni (albo **F11**) przywraca Cię z powrotem. Obraz trafia do **kamery wirtualnej**, którą wybierzesz w aplikacjach do rozmów wideo i do streamingu. Mikrofon i dźwięk nie są zmieniane.

*Corbie to dawne szkockie słowo oznaczające kruka.* Corbie jest niezależnie rozwijanym projektem, wywodzącym się z projektu [Vision](https://github.com/adamosmanski/Vision) Adama Osmańskiego (GPL-3.0), zob. *Licencja i autorstwo*.

> **Status: wersja eksperymentalna (2.2.0).** W teście na żywo na laptopie opiekuna projektu (około 16 minut, 27 przejść: znikanie i powrót pieczęcią dłoni oraz klawiszem **F11**) efekt działał, zostawałeś ukryty, dopóki sam nie wróciłeś, a Corbie nigdy nie przywrócił Cię sam. **Znany problem:** gdy jesteś ukryty, za poruszanymi dłońmi może ciągnąć się blady ślad. **Zoom, Microsoft Teams, Discord, Telegram Desktop i Google Meet nie były jeszcze testowane.** Nie twierdzimy, że problem „ducha” (zarysu ciała po zniknięciu) jest rozwiązany.

## Jak to działa

1. Kamerka (domyślnie wbudowana) dostarcza obraz 1280×720.
2. Model AI (Robust Video Matting, lokalnie, przez ONNX Runtime i DirectML) wycina osobę z tła.
3. Gdy znikasz, na GPU rysowane są setki animowanych kruków 3D, które wylatują z Twojej sylwetki, krążą wokół Ciebie i odlatują. Gdy kruków nie ma już na obrazie, w miejscu osoby widać **zapisane zdjęcie pustego pokoju** - całe ciało, włosy, dłonie i cień są *zastąpione* pikselami tego zdjęcia, nic nie jest rozmywane ani zgadywane.
4. Powrót to dokładne odwrócenie: kruki wracają i składają Cię z powrotem.
5. Stan jest trwały: **ukryty zostajesz tak długo, aż sam to zmienisz** (pieczęć, **F11**, **T**, skrót globalny lub przycisk). Żaden zegar, wykryta osoba ani błąd nie przywraca obrazu z kamery.

Kamerka nie widzi tego, co jest za Tobą, dlatego Corbie potrzebuje jednorazowej **kalibracji pustego pokoju** (poniżej). Bez niej Corbie Cię nie ukryje, tylko poprosi o kalibrację.

## Wymagania

- Windows 11, 64-bit (Windows 10 2004+ może działać, ale nie był testowany).
- Kamerka wbudowana albo USB. Testowano na wbudowanej kamerce 1280×720.
- Karta graficzna z obsługą Direct3D 11 (kruki 3D; bez niej używana jest oryginalna, płaska wersja 2D) oraz DirectML do wycinania osoby (bez niej wycinanie działa na procesorze, wolniej).
- Testowano na jednym laptopie: Intel Core Ultra 9 275HX, NVIDIA GeForce RTX 5070 Laptop, 32 GB RAM.

## Instalacja

Instalatory są w zakładce [Releases](https://github.com/jxctrl/Corbie/releases); Corbie 2.2.0 jest tam opublikowany jako **wersja wstępna** (pre-release). Aby zbudować instalator samodzielnie, zob. README.md, *Building from source*.

1. Pobierz `Corbie-Setup-<wersja>.exe` i porównaj jego SHA-256 z wartością w opisie wydania: `Get-FileHash .\Corbie-Setup-<wersja>.exe -Algorithm SHA256`.
2. Uruchom instalator. **Nie jest podpisany certyfikatem**, więc SmartScreen może ostrzegać: **Więcej informacji → Uruchom mimo to**. Windows raz poprosi o uprawnienia administratora (rejestracja kamery wirtualnej).
3. Corbie instaluje się w `C:\Program Files\Corbie` i **nie zastępuje** zainstalowanego Vision (inna tożsamość i ustawienia). **Nie uruchamiaj Corbie i Vision jednocześnie** - używają tego samego sterownika kamery wirtualnej.
4. Uruchom **Corbie** z menu Start.

Odinstalowanie: **Ustawienia → Aplikacje → Zainstalowane aplikacje → Corbie**. Deinstalator pyta, czy usunąć ustawienia i zdjęcie pokoju z `%AppData%\Corbie` (domyślnie zostają).

## Pierwsze uruchomienie: kalibracja pustego pokoju

Zrób to raz dla każdej kamery i powtórz, gdy kamera lub pokój się zmienią.

1. Uruchom Corbie i sprawdź, czy wybrana jest właściwa kamera.
2. W panelu **Teleportacja** naciśnij **Kalibruj pusty pokój**.
3. **Wyjdź całkowicie z kadru** i nie ruszaj niczego w pokoju. Corbie czeka, aż kadr będzie pusty i nieruchomy, po czym nagrywa około **6 sekund**. Krótkie dźwięki Windows oznaczają początek nagrania oraz wynik (udane albo nie).
4. Gdy pojawi się „Gotowe”, wróć przed kamerę. Zdjęcie zapisuje się w `%AppData%\Corbie\RoomPlates`. To zdjęcie Twojego pokoju - nie udostępniaj go.

## Znikanie i powrót

| Działanie | Efekt |
|---|---|
| **Pieczęć dłoni** (domyślnie „tygrys”: złączone dłonie, palce wskazujące w górę), trzymana ok. 0,6 s | znikasz; gdy jesteś ukryty - wracasz |
| **F11** | znikasz / wracasz (skrót globalny) |
| **Ctrl+Shift+V** (można zmienić) | znikasz / wracasz |
| **T** albo przycisk **Teleportacja** (okno Corbie na pierwszym planie) | znikasz / wracasz |

Jedna pieczęć = jedno przejście: żeby kolejna pieczęć zadziałała, rozluźnij dłonie na około sekundę. Podczas animacji dodatkowe polecenia są ignorowane. Pasek postępu pieczęci widać tylko w podglądzie, nigdy w obrazie wysyłanym do innych aplikacji.

**F11** to zapasowy skrót globalny na wypadek, gdyby pieczęć nie została rozpoznana. W przeglądarce F11 zwykle włącza pełny ekran; gdy Corbie działa, ten skrót jest przejęty - odznacz **Używaj też F11 jako skrótu zapasowego** w panelu Teleportacja, jeśli go potrzebujesz.

## Użycie w innej aplikacji

1. Najpierw uruchom **Corbie**, potem aplikację do rozmów.
2. W ustawieniach wideo tej aplikacji wybierz **Vision Virtual Camera** (nazwa pochodzi z rejestracji sterownika oryginalnego projektu; jeśli krok zmiany nazwy nie zadziałał, widnieje jako **DirectShow Softcam** - `tools\Rename-VirtualCamera.ps1` zmienia nazwę, wymaga uprawnień administratora).
3. Wyłącz fizyczną kamerkę w tej aplikacji - kamerka może być używana tylko przez jedną aplikację naraz.

Dostępny jest wyłącznie interfejs DirectShow (aplikacje 64-bitowe). **Żadna konkretna aplikacja nie została jeszcze zweryfikowana.**

## Rozwiązywanie problemów

- **Corbie prosi o kalibrację pustego pokoju** - brak zdjęcia pokoju dla tej kamery; zob. kalibracja.
- **Kalibracja ciągle startuje od nowa** - coś rusza się w kadrze (osoba, ekran, wentylator, migające światło, autoekspozycja). Usuń przyczynę i spróbuj ponownie.
- **Pokój wygląda inaczej po zniknięciu** - kamera lub pokój zmieniły się od kalibracji; skalibruj ponownie.
- **Jestem ukryty i chcę wrócić** - pieczęć (po rozluźnieniu dłoni), **F11**, **T**, skrót albo przycisk. Corbie nigdy nie przywraca Cię sam.
- **Aplikacja nie widzi kamery** - uruchom Corbie przed nią, zrestartuj ją całkowicie (także z zasobnika) i sprawdź, czy jest 64-bitowa.
- **Ok. 10 kl./s przy słabym świetle** - część kamer sama obniża liczbę klatek w ciemnym pokoju; przy dobrym świetle na laptopie testowym było 30 kl./s.
- **Ctrl+Shift+V nie wkleja już jako zwykły tekst** - Corbie przejmuje ten skrót, gdy działa; zmień go w panelu Teleportacja.
- **Diagnostyka** - ustaw zmienną `CORBIE_TRIGGER_LOG=1` przed uruchomieniem, aby zapisywać `trigger-log.csv` (zdarzenia i czasy, nigdy obrazy); `CORBIE_DATA_DIR` wskazuje inny katalog danych.

## Znane ograniczenia

- **Ślady za poruszanymi dłońmi.** W teście na żywo (jeden pokój, jedno oświetlenie) osoba była całkowicie zasłonięta, ale gdy ruszałeś dłońmi, ciągnął się za nimi blady ślad. Problem „ducha” **nie jest uznany za rozwiązany**; po zmianie światła tylko w części pokoju może też zostać blady zarys lub skok jasności.
- Płyta to nieruchome zdjęcie: rzeczy ruszające się w pustym pokoju (zasłona, ekran, zwierzę) wyglądają na zamrożone, gdy jesteś ukryty; rzeczy przestawione po kalibracji pojawiają się tam, gdzie były.
- Wyjście ma stałe **1280×720 przy 30 kl./s**. Wyjście 1080p nie jest zaimplementowane.
- Tylko DirectShow i tylko aplikacje 64-bitowe; testowano wyłącznie Windows 11 x64.
- Instalator i pliki wykonywalne **nie są podpisane**. Instalator uruchomiono tylko na komputerze opiekuna projektu (który ma już .NET, środowisko Visual C++ i oryginalny Vision), więc to **nie jest test na czystym komputerze**; **odinstalowanie nie zostało jeszcze sprawdzone**.
- Kamera wirtualna ma w tej wersji nazwę **Vision Virtual Camera**; zmiana na *Corbie Virtual Camera* jest planowana.
- Corbie nie dodaje własnej telemetrii, ale używana biblioteka ONNX Runtime może generować diagnostyczne zdarzenia śledzenia Windows (ETW); ta wersja ich nie wyłącza.
- Kalibracja może się nie udać: w teście na żywo pierwsza próba się nie powiodła, druga tak. W razie potrzeby powtórz ją.
- Aplikacja na Androida z oryginalnego projektu jest w repozytorium, ale nie była tu budowana ani testowana.
- Rozpoznawanie pieczęci może się mylić zależnie od światła i ułożenia dłoni; niezawodną rezerwą jest **F11**.

## Licencja i autorstwo

Corbie jest wolnym oprogramowaniem na licencji **GNU GPL v3.0** ([LICENSE](LICENSE)).

- **Dzieło oryginalne:** Vision, Copyright © Adam Osmański, <https://github.com/adamosmanski/Vision>, GPL-3.0. Corbie powstał z wersji 2.1.1 (commit `6a6ce0f`; prace nad Corbie rozpoczęto w grudniu 2026) i jest rozwijany osobno. Zachowano oryginalne informacje o prawach autorskich i licencji oraz pełną historię commitów.
- **Oryginał poszedł naprzód, a Corbie jeszcze nie.** 15 grudnia 2026 autor wydał Vision 3.0.0 (commit `0074e05`, tag `v3.0.0`): wspólny rdzeń aplikacji, port na Linuksa i własny wyzwalacz gestem dłoni. Corbie 2.2.0 **bazuje na wersji 2.1.1 i nie zawiera tych zmian**. Włączenie 3.0.0 to niewykonana praca: oba projekty zmieniały te same miejsca (układ projektów, gesty dłoni, skróty), więc wymaga decyzji projektowych, a nie mechanicznego scalenia. Własna praca Corbie jest na domyślnej gałęzi `corbie`, a jego wydania w zakładce Releases. Gałęzie `main` i `dev` oraz tagi `v2.1.0`, `v2.1.1` i `v3.0.0` pochodzą z historii oryginalnego projektu i zostają bez zmian ze względu na autorstwo; nie są wydaniami Corbie.
- **Zmiany (grudzień 2026)**, Copyright © Corbie contributors, również GPL-3.0: kruki 3D rysowane na GPU (oryginalne kruki 2D zostają jako rezerwa), kalibracja pustego pokoju i zastępowanie płytą, trwały stan „ukryty”, wykrywanie pieczęci dłoni, skrót zapasowy F11, dziennik diagnostyczny, instalator i skrypty pakowania, testy oraz zmiana nazwy na Corbie. Szczegóły: [CHANGELOG.md](CHANGELOG.md) i historia gita.
- **Składniki zewnętrzne:** [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) (wersja angielska obowiązuje; oryginał po polsku: [THIRD-PARTY-NOTICES.pl.md](THIRD-PARTY-NOTICES.pl.md)).
- Przycisk ☕ w Ustawieniach otwiera stronę wsparcia **oryginalnego projektu Vision**; Corbie nie ma własnej strony wpłat.
- Corbie **nie jest powiązany z autorem Vision (poza licencją) ani z właścicielami żadnej franczyzy**, która zainspirowała efekt. Nazwy technik z anime, filmów i gier opisują tylko inspirację; nie używamy oficjalnych grafik, logo, muzyki ani materiałów promocyjnych.
