<div align="center">

# GothicSaveEditor Redux v1.1.0

**Nowoczesny, wysokowydajny edytor zapisów gry, analizator różnic i wizualizator skryptów Daedalus dla Gothic 1, Gothic 2 (Noc Kruka) oraz dużych modyfikacji takich jak Odyseja (Odyssee).**

[![English](https://img.shields.io/badge/Language-English-4B5563?style=for-the-badge)](README.md)
[![Deutsch](https://img.shields.io/badge/Sprache-Deutsch-4B5563?style=for-the-badge)](README_DE.md)
[![Polski](https://img.shields.io/badge/Język-Polski-2563EB?style=for-the-badge)](README_PL.md)
[![Русский](https://img.shields.io/badge/Язык-Русский-4B5563?style=for-the-badge)](README_RU.md)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-16A34A?style=for-the-badge)](LICENSE.md)

</div>

---

## Dlaczego GothicSaveEditor Redux?

Przez wiele lat klasyczny GothicSaveEditor był niezastąpionym narzędziem do podglądu zapisów w **Gothic I i II**, naprawiania zablokowanych zmiennych zadań czy edycji wartości — jednak przy nowoczesnych, ogromnych modyfikacjach total-conversion, takich jak **Odyssee**, często osiągał swoje granice, zawieszał się lub wyłączał podczas wczytywania.

**GothicSaveEditor Redux** buduje narzędzie od podstaw: otwiera nawet gigantyczne zapisy z modów w ułamku sekundy, wygląda ostro na nowoczesnych ekranach Windows i automatycznie tworzy kopię zapasową zapisu przed każdą zmianą.

---

## Krótki poradnik: Zrozumienie zmiennych zadań

Plik `SAVEDAT.SAV` przechowuje wszystkie zmienne skryptowe gry — zarówno dla **czystego Gothic I i II**, jak i dla modów takich jak **Odyssee**:

| Prefiks | Znaczenie | Typowe wartości |
|---|---|---|
| `MIS_` | Status misji / zadania w dzienniku | `0` = Nierozpoczęte, `1` = W trakcie, `2` = Ukończone, `3` = Nieudane |
| `DIA_` | Opcja dialogowa NPC | `0` = Nadal dostępna, `1` = Już przeprowadzona / ukryta |
| *Bez prefiksu* | Liczniki i flagi (np. pokonani wrogowie, zebrane przedmioty) | Liczby całkowite |

> **Wskazówka:** Gdy zadanie utknie, samo ustawienie `DIA_...` na `1` zazwyczaj nie wystarczy — spowoduje to jedynie ukrycie opcji dialogowej. Sprawdź również powiązaną zmienną `MIS_...` lub odpowiedni licznik. **GothicSaveEditor Redux** automatycznie tworzy kopię zapasową przed każdym zapisem, więc możesz eksperymentować bezpiecznie.

---

## Najważniejsze funkcje

- **Save Diff i przywracanie 1 kliknięciem (`v1.1.0`)**
  - Porównuje dwa pliki `SAVEDAT.SAV` w milisekundach, filtruje szum silnika/modów za pomocą konfigurowalnych wyrażeń regularnych, grupuje tablice `aivar` i przywraca pojedyncze lub zbiorcze zmiany w pamięci bądź bezpośrednio na dysku z automatyczną kopią zapasową.
- **Wizualizator skryptów i zadań Daedalus (`v1.1.0`)**
  - Wbudowany dekompilator binarny dla `GOTHIC.DAT`, `.MOD` i `.VDF` (bez potrzeby używania zewnętrznego GothicSourcer) wraz z odpornym na błędy parserem `.d`, interaktywnym grafem z przybliżaniem i przesuwaniem (`C_INFO`, `MIS_`, `C_NPC`, `C_Item`, `Log_CreateTopic`, `B_LogEntry`) oraz żywymi kolorami statusów z wczytanego zapisu (ukończone, aktywne/dostępne, nieudane, zablokowane wraz z oceną warunków).
  - **Funkcje wygody wizualizatora (`FP1.2`):** Globalne szybkie wyszukiwanie (`Ctrl+F`) z tolerancją znaków diakrytycznych ZenGin i automatycznym centrowaniem, zwijany podgląd kodu Daedalus z wartościami z zapisu w czasie rzeczywistym, backtracking zmiennych (*„Kto ustawia / odczytuje?”* w dialogach, wyborach i funkcjach pomocniczych z przejściem 1 kliknięciem z Edytora zapisu, Save Diff i grafu) oraz eksport gotowego do kompilacji drzewa `.d` + `Gothic.src` z wyborem kodowania.
- **Nieblokujące sprawdzanie aktualizacji GitHub (`v1.1.0`)**
  - Sprawdzanie nowych wydań w tle na GitHub Releases z dyskretnym znacznikiem przy przycisku „O programie” (bez wyskakujących okienek przy starcie) oraz ręcznym sprawdzaniem i bezpośrednim linkiem w oknie „O programie”.
- **4 języki i kodowania ZenGin (`DE / EN / PL / RU`)**
  - Pełna polska lokalizacja (`pl-PL`, Windows-1250) obok języka niemieckiego, angielskiego i rosyjskiego.
- **Strukturalny parser `BinSafeReader` (.NET 10 / AnyCPU 64-bit)**
  - Bezpieczny wątkowo parser formatu ZenGin `BIN_SAFE` (`SAVEDAT.SAV`) oparty na `ReadOnlySpan<byte>`.
  - Naprawia błędy przesunięcia indeksów tablic, błędną interpretację nagłówka oraz awarie `OverflowException` na dużych zapisach z modów (np. Odyssee z 40 000–100 000+ zmiennych).
  - Bezalokacyjne naturalne sortowanie (`VariablesComparer`) obsługujące ciągi liczbowe dowolnej długości.
- **Atomowy zapis z kontrolą integralności (`SaveDatWriter`)**
  - Zapisuje wyłącznie zmodyfikowane wartości całkowite do pliku tymczasowego `.tmp`, wymusza zrzut na dysk (`Flush(true)`) i atomowo podmienia plik docelowy przez `File.Replace`.
  - Weryfikuje rozmiar pliku oraz sumę SHA-256 przed zapisem, aby wykryć zewnętrzne modyfikacje na dysku.
- **Automatyczne kopie zapasowe folderów (`BackupService`)**
  - Przed każdym zapisem kopiuje cały folder slotu `savegameN` do `%LOCALAPPDATA%\GothicSaveEditor\Backups\<Mod>\<Slot>_<Timestamp>\` z automatyczną rotacją.
  - Przerywa zapis w razie błędu tworzenia kopii zapasowej, aby zapis gry nigdy nie pozostał bez ochrony.
- **Nowoczesny i responsywny interfejs WPF**
  - Stylizacja MaterialDesign 3 z **trybem ciemnym** (domyślnym) i przełącznikiem **trybu jasnego**.
  - Obsługa `PerMonitorV2` HiDPI oraz czcionka `Segoe UI Variable` zapewniające ostry obraz na wyświetlaczach wysokiej rozdzielczości.
  - Asynchroniczne wczytywanie/zapisywanie z paskiem postępu i anulowaniem, wyszukiwanie w tle z opóźnieniem 250 ms oraz recykling wierszy `DataGrid`.
- **Wielojęzyczność i kodowania**
  - Pełna lokalizacja interfejsu w języku **angielskim**, **niemieckim**, **polskim** i **rosyjskim**.
  - Wybór kodowania zapisów i skryptów: **Windows-1252** (zachodnioeuropejskie / DE / EN), **Windows-1250** (środkowoeuropejskie / PL) oraz **Windows-1251** (cyrylica / RU).

---

## Wymagania i budowanie

- [.NET 10 SDK](https://dotnet.microsoft.com/) lub nowszy (Windows; do uruchomienia — Desktop Runtime 10+)

```bash
# Zbuduj rozwiązanie
dotnet build GothicSaveEditor.sln

# Uruchom testy jednostkowe i roundtrip
dotnet test GothicSaveEditor.sln

# Uruchom aplikację
dotnet run --project src/GSE.Desktop/GSE.Desktop.csproj
```

---

## Struktura projektu

- `src/GSE.Desktop` — aplikacja desktopowa WPF (`net10.0-windows`, `AssemblyName=GothicSaveEditor`, `CommunityToolkit.Mvvm`, `MaterialDesignThemes` 5.2.1, `NLog` 5.4.0)
- `src/GSE.Core` — niezależna od platformy biblioteka bazowa (`EncodingHelper`, `NaturalStringComparer`, `VdfReader`, `GitHubUpdateService`, `IGseEventBus`, `ISaveVariableStateProvider`)
- `src/GSE.SaveGame` — parser ZenGin `BIN_SAFE`, atomowy zapis i silnik porównywania/przywracania (`BinSafeReader`, `SaveDatWriter`, `BackupService`, `SaveDiffEngine`, `SaveRevertService`)
- `src/GSE.Daedalus` — parser `.d` Daedalus, dekompilator `GOTHIC.DAT`/`.MOD`/`.VDF`, generator grafu, szybkie wyszukiwanie (`DaedalusSearchIndex`), backtracking zmiennych (`DaedalusVariableReferenceIndex`), podgląd kodu na żywo (`DaedalusCodePreviewService`) oraz eksporter `.d` + `Gothic.src` (`DaedalusScriptExporter`)
- `tests/GSE.Tests` — zestaw testów xUnit (94 testy: porównanie ze zrzutem, roundtrip SHA-256, fuzzing, rotacja kopii, kodowania, Save Diff/Revert, dekompilator/wyszukiwanie/backtracking/podgląd/eksport Daedalus, parytet lokalizacji, izolacja architektury)

---

## Licencja i podziękowania

- **Licencja:** **GothicSaveEditor Redux** (v1.0.0+) jest udostępniany na licencji **GNU General Public License v3.0 (GNU GPLv3)** — zobacz [`LICENSE.md`](LICENSE.md).
- **Podziękowania:** Oparty na oryginalnym forku **GothicSaveEditor** autorstwa **Flycrafting** (2019, licencja MIT; pierwotny autor: **RightMAN**).

## Rozwój i przejrzystość

Migracja do .NET 10, przeprojektowanie interfejsu użytkownika, a także duża część modernizacji kodu i testów jednostkowych zostały zrealizowane z pomocą narzędzi AI (Claude i Gemini), a następnie ręcznie zweryfikowane i przetestowane na rzeczywistych zapisach gry (w tym *Odyssee*).
