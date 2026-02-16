# MazeGenerator.cs & MoveToGoalAgent1.cs – dokumentacja

Ten dokument opisuje dwa kluczowe skrypty używane do trenowania agenta ML-Agents w środowisku labiryntu: generator planszy (`MazeGenerator`) oraz inteligencję agenta (`MoveToGoalAgent1`). W kolejnych sekcjach znajdziesz podsumowanie ról, konfiguracji, publicznych API oraz sugerowanych sposobów pracy z tymi komponentami.

---

## MazeGenerator.cs

### Rola i przepływ działania
- Odpowiada za budowę siatki labiryntu 2D oraz rozmieszczenie ścian (`wallPrefab`) w świecie Unity.
- Udostępnia kilka trybów generowania (curriculum) oraz narzędzia do wybierania pozycji startu i celu treningu.
- Przelicza relację między współrzędnymi siatki a światem 3D (`WorldFromCell`, `CellFromWorld`), dzięki czemu reszta systemu może odwoływać się do labiryntu w prosty sposób.

### Kluczowe pola konfiguracyjne
- **Grid**: `width`, `height` (wymuszana nieparzystość), `cellSize`, `origin`.
- **Prefaby / materiały**: referencje na prefab ściany (`wallPrefab`), rodzica ścian (`wallsParent`) oraz opcjonalną podłogę (`floorRenderer`).
- **Losowanie**: `seed`, `randomSeedEachRun` kontrolujące ziarno RNG.

### Tryby curriculum
`CurriculumStage` definiuje cztery warianty mapy:
1. `Empty` – teren bez ścian.
2. `Straight` – jeden prosty korytarz z poszerzeniami.
3. `TwoTurns` – układ w kształcie litery Z.
4. `Full` – pełny labirynt generowany metodą depth-first search (backtracker).

Publiczna metoda `Regenerate(CurriculumStage stage)` wybiera odpowiedni wariant i finalizuje go poprzez postawienie ścian oraz skalowanie podłogi. `Regenerate()` bez parametrów tworzy pełny labirynt.

### Algorytm pełnego labiryntu
- Losowo przegląda sąsiadów odległych o dwie komórki (`dirs2`), rzeźbiąc przejścia po drodze i cofając się na ślepych zaułkach.
- Po zakończeniu wypełnia siatkę prefabami ścian (`BuildWallsFromWalkable`) oraz aktualizuje rozmiar podłogi (`UpdateFloorScale`).

### API wspierające agenta
- `TryPickAgentAndGoal(int minManhattan, int straightLength, int maxAttempts, out Vector3 agentPos, out Vector3 goalPos)` – główna metoda doboru pary start/meta. Preferuje korytarz prosty, a przy niepowodzeniu wraca do losowego doboru.
- `TryGetRandomReachablePair(...)` – losuje dwie komórki, weryfikując wymaganą odległość Manhattan oraz osiągalność (`Reachable`).
- `TryFindNearestWalkableWorld` i `SnapWorldToCellCenter` – narzędzia do korygowania pozycji obiektów w świecie, gdy trafiają poza siatkę lub w ścianę.

### Pomocnicze narzędzia siatki
- `Inside`, `IsWalkable`, `WorldFromCell`, `CellFromWorld`, `GetRandomFreeCell`, `GetRandomFreeCellOdd`.
- Metody wspierają zarówno generowanie, jak i późniejszą walidację pozycji agentów/obiektów.

### Najważniejsze uwagi projektowe
- Generator zakłada nieparzyste wymiary planszy; koryguje wartości, jeśli podano parzyste.
- Wszystkie ściany są dziećmi `wallsParent`, co ułatwia czyszczenie sceny przy regeneracji.
- W trybach uproszczonych korytarze są sztucznie poszerzane, żeby agent miał większą swobodę manewru.

---

## MoveToGoalAgent1.cs

### Rola i cykl życia
- Dziedziczy po `Agent` (ML-Agents) i steruje poruszaniem się agenta do celu (`targetTransform`).
- Na starcie (`Initialize`) pobiera komponenty fizyczne, zapamiętuje pozycje referencyjne i upewnia się, że collider nie jest triggerem.
- Każdy epizod (`OnEpisodeBegin`) resetuje środowisko, dobiera poziom trudności, ustawia pozycje agenta i celu oraz czyści stany ruchu.

### Współpraca z MazeGenerator
- W trybie z labiryntem wywołuje `maze.Regenerate(stage)` zgodnie z harmonogramem (`regenerateEveryNEpisodes`, wymuszenie po zmianie poziomu).
- Korzysta z `TryPickAgentAndGoal`, aby otrzymać sprawdzone pozycje spełniające minimalną odległość.
- Wywołuje `SnapWorldToCellCenter` oraz dodatkową walidację (`FixIfNotWalkableOrOverlapping`), która przesuwa obiekty z kolizjami do najbliższych bezpiecznych komórek.

### Kontrola trudności (curriculum)
- Dwa tryby: `Auto` (dynamiczny) i `Forced` (stały).
- `StageOrder` mapuje indeks trudności na etapy generatora.
- System auto-promocji/degradacji śledzi rolling success rate w oknie `srWindow`. Próg awansu (`promoteAtSR`) i degradowania (`demoteAtSR`) wymaga minimalnej liczby epizodów (`minEpisodesPerStage`). Po zmianie wymusza regenerację mapy.
- Dodatkowy „legacy” mechanizm (`ComputeCurriculumMinDistance`) zwiększa wymagany dystans start-meta podczas rozgrzewki (`warmupEpisodes`, `warmupDifficulty`).

### Observations & Actions
- `CollectObservations` dodaje wektor do celu (2D + odległość), prędkość lokalną agenta oraz ostatnią akcję (łącznie 7 wartości).
- `OnActionReceived` interpretuje dwie akcje ciągłe (X/Z), stosuje dead zone oraz zapamiętuje wektor sterowania.
- W `Heuristic` można sterować agentem klawiaturą (`Horizontal`/`Vertical`).

### Ruch i fizyka
- W `FixedUpdate` wygładza wejście (`actionSmoothing`) i porusza `Rigidbody` metodą `MovePosition`, żeby zachować kolizje.
- Monitoruje liczbę kroków (`maxStepsPerEpisode`) oraz stagnację ruchu (`stagnantStepsLimit`, `minProgressPerCheck`). W przypadku braku progresu kończy epizod z karą (`stagnationPenalty`).

### System nagród
- `stepPenalty` – stała kara za krok (opcjonalnie 0).
- `progressCoef` – nagroda proporcjonalna do zmniejszenia dystansu.
- `headingCoef` – premiuje zgodność kierunku ruchu z wektorem do celu.
- Nagroda za zwycięstwo `+1.0` przy wejściu w trigger `Finish` lub osiągnięciu dystansu `winRadius`.
- Kara `-0.10` przy kolizji ze ścianą (`tag "wall"`).
- Każde zakończenie epizodu aktualizuje statystyki sukcesu (`Academy.Instance.StatsRecorder`), z których korzysta system curriculum.

### Dodatkowe funkcje
- `EnsureTarget(bool warnIfMany = false)` – wyszukuje obiekt z tagiem `Finish`.
- `FixIfNotWalkableOrOverlapping` – zapewnia, że agent i cel stoją na przejściach oraz nie nachodzą na ściany (używa `Physics.CheckBox` i `MazeGenerator.TryFindNearestWalkableWorld`).
- Fallback spawn (gdy `maze == null`) wykorzystuje `FindFreeWorldPosition`, aby rozmieścić obiekty bez kolizji w losowej okolicy.

---

## Integracja i dobre praktyki
- Ustaw `MazeGenerator` oraz `MoveToGoalAgent1` na tej samej scenie; przypnij referencję generatora w inspektorze agenta.
- Upewnij się, że prefab ściany posiada tag `wall` oraz warstwę na którą wskazują maski (`wallMask`, `wallMaskForOverlap`).
- `Finish` powinien mieć collider typu trigger i tag `Finish`; jego referencja jest wymagana przez agenta.
- Przy zmianach rozmiaru labiryntu pamiętaj o aktualizacji podłogi (skrypt zrobi to automatycznie, jeśli `floorRenderer` jest ustawiony).
- Monitoruj wskaźniki w `StatsRecorder` (np. `curriculum/rolling_success_rate`), aby śledzić progres nauki i ewentualnie dostosować progi promocji/degradacji.

---

## Najczęstsze modyfikacje
1. **Zmiana poziomu trudności** – ustaw `difficultyMode` na `Forced` i wybierz `forcedStage`, aby testować konkretne scenariusze.
2. **Balans nagród** – dostosuj `progressCoef`, `headingCoef`, `stagnationPenalty` w zależności od tego, czy agent zbyt mocno oscyluje lub zatrzymuje się.
3. **Rozgrzewka** – zmodyfikuj `warmupEpisodes`, `warmupDifficulty` oraz `straightStartLength`, aby kontrolować, jak szybko agent przechodzi z prostych korytarzy do pełnego labiryntu.
4. **Parametry spawnu** – dopasuj `agentYOffset`, `finishYOffset` i `targetCheckHalfExtents`, jeśli zmienisz skalę modelu agenta lub ścian.

---

## Rozszerzenia
- Dodanie kolejnych trybów w `CurriculumStage` można zrealizować, rozbudowując `Regenerate(CurriculumStage stage)` oraz implementując nową metodę budowy siatki.
- W `MoveToGoalAgent1` łatwo dodać nowe obserwacje (np. odległość od najbliższej ściany) poprzez rozwinięcie `CollectObservations`.
- Jeżeli planujesz wykorzystać niestandardowy system nagród, pamiętaj o zachowaniu kompatybilności z istniejącym logowaniem statystyk, aby nie zaburzyć curriculum.

---

## Szybka lista kontrolna
- [ ] `MazeGenerator` podłączony i skonfigurowany (prefaby, wymiary, floorRenderer).
- [ ] `MoveToGoalAgent1` posiada referencje do `maze` oraz `targetTransform`.
- [ ] Ściany mają tag `wall`, cel – tag `Finish`.
- [ ] Maski kolizji (`wallMask`, `wallMaskForOverlap`) obejmują warstwy ścian.
- [ ] Wartości `minManhattanDistance`, `warmupEpisodes`, `straightStartLength` są dostosowane do rozmiaru labiryntu.

Dokument aktualizuj wraz ze zmianami w kodzie, aby zachować spójność informacji dla zespołu trenującego agentów.

