# BetterRDP — wdrożenie dla administratora

Przewodnik instalacji hosta na stacji, która ma obsługiwać **wiele równoczesnych sesji RDP**. Klienci łączą się zwykłym `mstsc` / Windows App — **nie instalują BetterRDP**.

Szczegóły architektury: [ARCHITECTURE.md](ARCHITECTURE.md). Checklist testów: [TEST-CHECKLIST.md](TEST-CHECKLIST.md).

---

## Wymagania (Windows Pro)

| Wymaganie | Szczegóły |
| --- | --- |
| System | **Windows 10 Pro** lub **Windows 11 Pro** (x64), build ≥ 17763 |
| Edycja | **Pro** (lub Enterprise / Education z hostem RDP). **Home nie jest wspierany** — nie ma wbudowanego hosta Remote Desktop. |
| Uprawnienia | Konto z **administratorem** (UAC). Aplikacja i instalator żądają elevacji. |
| Architektura | Tylko **64-bit** (`win-x64`). |
| RDP | Remote Desktop włączony w ustawieniach Windows; usługa **TermService** działa. |
| Sieć | Port listenera (domyślnie **3389/TCP**) otwarty lokalnie i w firewallu; NLA zalecane. |
| Kolizje | **Brak** RDP Wrapper / innych patchy `termsrv` — BetterRDP nie instaluje się nad obcym `ServiceDll`. |

Windows Server + Remote Desktop Services to osobna, oficjalna ścieżka multi-session Microsoftu. BetterRDP jest skierowany na **stacje Pro**, nie zastępuje RDS.

### Dlaczego Pro?

Na Windows Pro system dopuszcza zazwyczaj **jedną interaktywną sesję** naraz — drugie logowanie RDP rozłącza poprzednie. BetterRDP instaluje silnik (`ServiceDll` wrapper), który **w pamięci** łagodzi ten limit dla wspieranych buildów `termsrv.dll`. Plik `termsrv.dll` na dysku **nie jest** nadpisywany.

---

## Co instalujesz

1. **Aplikacja hosta** (`BetterRDP.exe`) — panel: Sesje, Użytkownicy, Połączenie, Silnik, Ustawienia. Zamknięcie okna zostawia ikonę w zasobniku. Pełne wyłączenie jest w menu tej ikony i pyta o hasło administratora.
2. **Usługa w tle** (`BetterRDP.Service.exe`, usługa Windows `BetterRDP`, konto LocalSystem) — startuje z systemem, zanim ktokolwiek się zaloguje, i utrzymuje działający `TermService`. Nie ma okna. Przy starcie komputera nie pyta o hasło.
3. **Payload silnika** (folder `Engine\` obok EXE) — `BetterRDP.SessionEngine.dll` + INI. Po **Zainstaluj** w UI trafia do `%ProgramFiles%\BetterRDP\Engine\` i może zostać podpięty jako `ServiceDll` TermService.

Instalator Setup opcjonalnie: skrót na Pulpicie oraz usługa startująca z systemem. Stary wpis `HKCU\...\Run` jest usuwany.

---

## Instalacja (zalecana: Setup)

### Gotowy pakiet

1. Pobierz `BetterRDP-Setup-<wersja>.exe` z [Releases](https://github.com/UNITRONIX/BetterRDP/releases) (lub zbuduj lokalnie — poniżej).
2. Uruchom Setup → potwierdź UAC.
3. Wybierz katalog (domyślnie `%ProgramFiles%\BetterRDP`).
4. Opcjonalnie: ikona na Pulpicie, usługa BetterRDP przy starcie systemu.
5. Po instalacji uruchom **BetterRDP** (znowu UAC).

### Budowa Setup z repozytorium

Wymaga: .NET 8 SDK, VS Build Tools (MSVC x64) na silnik natywny, [Inno Setup 6+](https://jrsoftware.org/isinfo.php).

```powershell
winget install JRSoftware.InnoSetup
powershell -File scripts\build-installer.ps1
```

Wynik: `artifacts\setup\BetterRDP-Setup-<wersja>.exe`.

Sam publish bez instalatora:

```powershell
powershell -File native\BetterRDP.SessionEngine\build.ps1
powershell -File scripts\publish-host.ps1
# Katalog: artifacts\host\  (BetterRDP.exe + BetterRDP.lnk + Engine\)
```

Uruchom `BetterRDP.exe` z elevacją.

---

## Pierwsze uruchomienie

1. Aplikacja startuje w **trybie podglądu**. Mutacje (sesje: Rozłącz/Wyloguj, Silnik, Połączenie, Użytkownicy, Ustawienia) wymagają **trybu operatora** — przycisk w stopce nawigacji + ponowne poświadczenia administratora (CredUI). Blokada wraca po ~10 min bezczynności.
2. **Ustawienia Windows** → włącz Remote Desktop, jeśli strona **Połączenie** pokazuje, że jest wyłączone.
3. **Użytkownicy** (jako operator) — utwórz lokalne konto albo dodaj istniejące `DOMENA\konto` / UPN do grupy *Remote Desktop Users*. Konta lokalne z Happy path są RDP-zdolne (grupa RDP). Hasło domenowe i status konta AD pozostają po stronie domeny.
4. **Połączenie** — sprawdź: TermService, nasłuch, firewall, NLA; wyeksportuj `.rdp` dla klienta (hasło nigdy nie trafia do pliku).
5. **Silnik** → **Zainstaluj**:
   - kopiuje DLL/INI do `%ProgramFiles%\BetterRDP\Engine\`,
   - zapisuje zrzut oryginalnego `ServiceDll` (`windows-state.json`),
   - ustawia `ServiceDll` na wrapper i **restartuje TermService**.
6. Oczekiwany status: **Gotowy (włączony)**, health **Zdrowy**, limit sesji **Wyłączony (wiele sesji)** — o ile INI ma sekcję dla Twojej wersji `termsrv.dll`.
6. Z drugiego PC / drugiego konta: `mstsc /v:<host>` — obie sesje powinny zostać aktywne.

Bez silnika (status **Nie zainstalowany**) drugi logon może rozłączyć konsolę — to normalne zachowanie Pro.

---

## Statusy silnika (strona Silnik)

| Capability | Znaczenie | Co robić |
| --- | --- | --- |
| **Nie zainstalowany** | Brak plików w Program Files / stock `termsrv` | **Zainstaluj** (wymaga `Engine\` obok EXE) |
| **Gotowy (włączony)** | Wrapper aktywny, INI pasuje do buildu | OK — wiele sesji |
| **Wyłączony (bezpieczny WU)** | Pliki są, `ServiceDll` = stock termsrv | Bezpieczne przed Windows Update; potem **Włącz** |
| **Build nieobsługiwany** | Wrapper podpięty, ale brak sekcji INI dla `termsrv` FileVersion | **Wyłącz** → uzupełnij INI → **Włącz** |
| Obcy wrapper / kolizja | Inny `ServiceDll` lub pozostałości RDPWrap | Odinstaluj konflikt, potem BetterRDP |

Akcje:

| Przycisk | Efekt |
| --- | --- |
| **Zainstaluj** | Deploy + włączenie limitu wyłączonego |
| **Włącz** | `ServiceDll` → BetterRDP (pliki muszą istnieć) |
| **Wyłącz** | Przywraca zrzut `ServiceDll` (stock), **zostawia pliki** — przed WU |
| **Odinstaluj** | Przywraca stock + usuwa pliki silnika |
| **Odśwież** | Ponowny health check |

---

## Windows Update (ważne)

1. Przed aktualizacją Windows: **Silnik → Wyłącz**.
2. Zainstaluj aktualizacje i zrestartuj hosta.
3. Sprawdź FileVersion `termsrv.dll` (Silnik pokazuje wersję).
4. Jeśli status **Build nieobsługiwany** — uzupełnij sekcję w `BetterRDP.SessionEngine.ini` (katalog silnika / payload), skopiuj zaktualizowany INI przy **Włącz** lub przeinstaluj silnik.
5. **Włącz** dopiero gdy INI ma matchingową sekcję.

**Nigdy nie zostawiaj włączonego silnika na nieznanym buildzie `termsrv` podczas WU** — dlatego istnieje tryb Disabled z zachowaniem plików.

---

## Odinstalowanie

### Przez Add/Remove Programs (Setup)

Uninstaller:

1. Zatrzymuje `BetterRDP.exe`.
2. Uruchamia `restore-termservice.ps1` — jeśli `ServiceDll` wskazywał na silnik, przywraca zrzut / stock `termsrv.dll` i restartuje TermService.
3. Usuwa pliki aplikacji (w tym `Engine\` w katalogu instalacji).

### Ręcznie / bez Setup

1. W aplikacji: **Silnik → Odinstaluj** (albo **Wyłącz**, potem usuń katalog).
2. Usuń folder aplikacji / `%ProgramFiles%\BetterRDP` jeśli został.

Po poprawnym odinstalowaniu TermService znów ładuje stock `termsrv.dll`.

---

## Troubleshooting

### Nie mogę się połączyć (mstsc)

| Objaw | Sprawdź |
| --- | --- |
| Timeout / „nie można połączyć” | **Połączenie**: RDP włączony? TermService działa? Port? Firewall (inbound TCP)? |
| Odmowa logowania | Konto w *Remote Desktop Users* lub Administrators; poprawne hasło; NLA |
| Działa lokalnie, nie z LAN | Reguła firewalla, NAT/VPN, inny port w Ustawieniach BetterRDP |

### Drugie połączenie zabija pierwszą sesję

Silnik nie jest **Gotowy**. Status **Nie zainstalowany** / **Wyłączony** / **Build nieobsługiwany**. Zainstaluj lub uzupełnij INI i włącz.

### „Brak BetterRDP.SessionEngine.dll w folderze Engine”

Publish bez natywnego buildu. Uruchom `native\BetterRDP.SessionEngine\build.ps1`, potem `publish-host.ps1` / Setup.

### „Kolizja z innym patchiem / RDP wrapperem”

Odinstaluj RDP Wrapper (lub inny obcy `ServiceDll`), usuń pozostałości (`rdpwrap.dll` / foldery RDP Wrapper). Dopiero potem **Zainstaluj** BetterRDP.

### „The process cannot access the file … BetterRDP.SessionEngine.dll”

Plik silnika jest zablokowany (często TermService). Nowsze buildy zatrzymują TermService przed nadpisaniem i pomijają kopiowanie przy tym samym SHA-256. Workaround: `Stop-Service TermService -Force`, potem **Włącz**.

### TermService nie startuje po Włącz / Zainstaluj

1. **Wyłącz** silnik (przywrócenie stock).
2. Sprawdź Event Viewer → System / Application pod TermService.
3. Upewnij się, że DLL/INI istnieją i INI jest czytelny.
4. Nie mieszaj BetterRDP z ręczną edycją `ServiceDll`.

### Build nieobsługiwany po Windows Update

To oczekiwane, gdy Microsoft wypuszcza nowy `termsrv.dll`. Wyłącz silnik, dodaj sekcję `[Major.Minor.Build.Revision]` do INI (patrz komentarze w pliku), włącz ponownie.

### UAC / druga ikona w tray

Aplikacja jest **single-instance** i wymaga admina. Drugie uruchomienie powinno przywrócić istniejące okno, nie dublować tray.

### Setup nie kompiluje się

```text
Inno Setup compiler (ISCC.exe) not found
```

`winget install JRSoftware.InnoSetup` albo `scripts\build-installer.ps1 -InnoCompiler "C:\...\ISCC.exe"`.

---

## Szybka ściąga ścieżek

| Element | Ścieżka |
| --- | --- |
| Aplikacja (Setup) | `%ProgramFiles%\BetterRDP\BetterRDP.exe` |
| Payload przy publish | `artifacts\host\Engine\` |
| Silnik po instalacji z UI | `%ProgramFiles%\BetterRDP\Engine\` |
| Zrzut ServiceDll | `...\Engine\windows-state.json` |
| ServiceDll (rejestr) | `HKLM\SYSTEM\CurrentControlSet\Services\TermService\Parameters\ServiceDll` |
| Usługa w tle (opcjonalna) | Usługa Windows `BetterRDP` (`BetterRDP.Service.exe`, LocalSystem, start automatyczny) |

---

## Bezpieczeństwo (skrót dla admina)

- Hasła **nie** trafiają do eksportowanych `.rdp` (`prompt for credentials`).
- Silnik nie patchuje `termsrv.dll` na dysku — tylko wrapper + patch w pamięci.
- Przed WU używaj **Wyłącz**.
- Nie łącz BetterRDP z RDPWrap ani ręcznymi patchami `termsrv`.
- Ogranicz dostęp sieciowy do portu RDP (firewall, VPN); używaj silnych haseł / kont z minimalnymi uprawnieniami w grupie RDP Users.
