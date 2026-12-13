# GitVisualizer – Spezifikation

| | |
|---|---|
| Version | 0.4 (Entwurf) |
| Datum | 2026-12-13 |
| Status | Zur Abstimmung, derzeit keine offenen Punkte |

## 1. Überblick

### 1.1 Ziel

GitVisualizer ist eine Desktop-Applikation für Windows, Linux und macOS, die die Struktur eines lokalen Git-Repositories graphisch darstellt. Sie richtet sich an Personen ohne Git-Erfahrung. Während jemand im Terminal oder in einer IDE mit Git arbeitet, zeigt die Applikation daneben, was sich im Repository verändert.

Die Applikation ist ein reines Anzeigewerkzeug. Sie löst keine Git-Aktionen aus und verändert das Repository nicht.

### 1.2 Lernziele

Die Darstellung soll folgende Konzepte verständlich machen. Jede Funktion muss mindestens eines davon unterstützen.

| ID | Konzept |
|---|---|
| L1 | Ein Commit ist ein unveränderlicher Schnappschuss und verweist auf seine Eltern. |
| L2 | Ein Branch ist nur ein beweglicher Zeiger auf einen Commit. |
| L3 | `HEAD` zeigt auf den aktuellen Branch oder direkt auf einen Commit (detached HEAD). |
| L4 | Dateien durchlaufen Working Directory, Index und Repository. |
| L5 | Merge, Fast-Forward und Rebase führen zu unterschiedlichen Graphstrukturen. |
| L6 | `origin/main` ist der zuletzt bekannte Stand des Remotes, nicht dessen aktueller Stand. |
| L7 | `amend`, `rebase` und `reset` löschen Commits nicht sofort, sondern machen sie unerreichbar. |
| L8 | Git speichert Inhalte als Objekte (Commit, Tree, Blob, Tag), die über ihren Hash adressiert und wiederverwendet werden. |

### 1.3 Einsatzszenarien

Beide Szenarien sind gleichwertig.

- **Live-Demo:** Eine Lehrperson führt Git-Befehle am Beamer vor. Die Applikation läuft neben dem Terminal. Wichtig sind große Darstellung, klar sichtbare Änderungen und die Möglichkeit, zu einem früheren Zustand zurückzuspringen.
- **Selbststudium:** Lernende arbeiten allein an Übungen. Wichtig sind Erklärungen zu allen sichtbaren Elementen und verständliche Meldungen.

### 1.4 Nicht-Ziele

- Ausführen von Git-Aktionen (commit, checkout, merge, fetch, push usw.)
- Netzwerkzugriffe jeder Art, auch keine Abfrage von Remotes
- Ersatz für einen vollwertigen Git-Client
- Analyse sehr großer Repositories
- Zeilenweise Darstellung von Änderungen (Diff) in Version 1.0
- Übungsaufgaben, Quiz oder Lernfortschritt

### 1.5 Getroffene Entscheidungen

| Thema | Entscheidung |
|---|---|
| Technologie | C# / .NET mit Avalonia |
| Git-Zugriff | Installierte Git-Kommandozeile, nur lesende Befehle |
| Repository-Größe | Flüssig bis ca. 1.000 Commits |
| Änderungen | Animation, Ereignisprotokoll und Zeitreise innerhalb der Sitzung |
| Objektansicht | Fester Bestandteil von Version 1.0, bei Bedarf einschaltbare Ergänzung im Commit-Graphen |
| Graph-Richtung | Standardmäßig vertikal, neuester Commit oben |
| Sprache | Oberfläche, Quellcode und Kommentare auf Englisch, Spezifikation auf Deutsch (Abschnitt 11.5) |
| Verteilung | Open Source (MIT-Lizenz), portable Pakete ohne kostenpflichtige Signatur über GitHub Releases |

### 1.6 Prioritäten

**MUSS:** für Version 1.0 zwingend. **SOLL:** für Version 1.0 vorgesehen, Verschiebung nur mit Begründung. **KANN:** Erweiterung für später.

## 2. Begriffe

| Begriff | Bedeutung in diesem Dokument |
|---|---|
| Ref | Benannter Zeiger: lokaler Branch, Remote-Tracking-Branch, Tag, Stash |
| Erreichbar | Commit, der von mindestens einer Ref oder von `HEAD` aus über Eltern-Verweise gefunden wird |
| Unerreichbar | Vorhandener Commit, für den das nicht gilt, auch wenn der Reflog ihn noch kennt |
| Zustand (Snapshot) | Vollständiges, unveränderliches Abbild aller dargestellten Repository-Daten zu einem Zeitpunkt |
| Ereignis | Aus zwei aufeinanderfolgenden Zuständen abgeleitete Änderung |
| Live-Modus | Anzeige des aktuellen Zustands |
| Verlaufsmodus | Anzeige eines früheren Zustands der Sitzung |

## 3. Bedienoberfläche

### 3.1 Aufbau

```text
+--------------------------------------------------------------------------+
| [Open...] C:\demo\my-repo               LIVE | [ ] Objects | Present | ? |
+----------------------------------------------------+---------------------+
|                                                    | Details / Explain   |
|   o  a1b2c3  Merge feature  <- [main] <- (HEAD)    |                     |
|   |\                                               | Commit a1b2c3       |
|   | o  d4e5f6  Add login    <- [feature]           | Author, date        |
|   o |  0718aa  Fix typo     <- {origin/main}       | Message, parents    |
|   |/                                               | Changed files       |
|   o  9bc0de  Initial commit <- <v1.0>              |                     |
|                                                    | "What is this?"     |
+----------------------------------------------------+---------------------+
| Working Directory     | Index (Staged)        | Last Commit (HEAD)       |
| ? notes.txt           | M main.c              | main.c  README.md        |
+--------------------------------------------------------------------------+
| Events  14:02:11  Branch main moved from 0718aa to a1b2c3 (merge)        |
| Time    |--o----o--------o-----------o-->  LIVE                          |
+--------------------------------------------------------------------------+
```

Die Skizze legt die Bereiche fest, nicht die endgültige Gestaltung.

- **UI-1 (MUSS)** Das Hauptfenster enthält die Graph-Ansicht, den Detailbereich, den Bereich „Working Directory / Index“, das Ereignisprotokoll und die Zeitleiste.
- **UI-2 (MUSS)** Alle Bereiche außer der Graph-Ansicht sind ein- und ausblendbar. Ihre Größe ist veränderbar.
- **UI-3 (MUSS)** Es gibt genau eine Graph-Ansicht. Standardmäßig zeigt sie die Historie (Abschnitt 5). Die Objektansicht (Abschnitt 8) ergänzt sie bei Bedarf um Trees und Blobs. Auswahl, Zoom und Bildausschnitt bleiben beim Ein- und Ausschalten erhalten.
- **UI-4 (MUSS)** Die Applikation enthält keine Bedienelemente, die wie Git-Aktionen wirken. Das Verschieben von Elementen im Graphen per Maus ist nicht möglich.
- **UI-5 (MUSS)** Die Oberfläche ist Englisch. Fachbegriffe entsprechen der offiziellen Git-Dokumentation.
- **UI-6 (SOLL)** Helles und dunkles Farbschema, standardmäßig nach Systemeinstellung.
- **UI-7 (SOLL)** Fenstergröße, Bereichsaufteilung und Anzeigeoptionen werden gespeichert.
- **UI-8 (KANN)** Export der aktuellen Graph-Ansicht als PNG oder SVG.

### 3.2 Navigation

- **NAV-1 (MUSS)** Zoomen, Verschieben, „Fit to window“ und „Go to HEAD“.
- **NAV-2 (MUSS)** Ein Klick wählt ein Element aus und zeigt Details. Vorfahren des ausgewählten Commits werden hervorgehoben.
- **NAV-3 (SOLL)** Suche nach Hash-Präfix, Commit-Nachricht, Autor und Ref-Name.
- **NAV-4 (SOLL)** Alle Funktionen sind per Tastatur erreichbar.
- **NAV-5 (SOLL)** Hashes und Refs können in die Zwischenablage kopiert werden.

### 3.3 Präsentationsmodus

- **PRE-1 (MUSS)** Ein Tastendruck schaltet den Präsentationsmodus um: größere Schrift und Knoten, stärkere Linien, nur Graph-Ansicht und letztes Ereignis.
- **PRE-2 (MUSS)** Die Skalierung der Oberfläche ist unabhängig vom Zoom des Graphen einstellbar (100 % bis 250 %).
- **PRE-3 (SOLL)** Das Fenster kann im Vordergrund gehalten werden, sofern die Plattform das zulässt.
- **PRE-4 (SOLL)** Die Darstellung bleibt bei 640 px Fensterbreite benutzbar, damit ein Terminal daneben Platz hat.
- **PRE-5 (SOLL)** Die Animationsgeschwindigkeit ist einstellbar.

## 4. Repository öffnen

- **REP-1 (MUSS)** Der Pfad kann eingegeben, über einen Ordnerdialog gewählt oder per Drag-and-drop übergeben werden.
- **REP-2 (MUSS)** Liegt der Pfad in einem Unterordner eines Repositories, wird dessen Wurzel verwendet und angezeigt.
- **REP-3 (MUSS)** Es ist genau ein Repository pro Fenster geöffnet. Beim Wechsel wird der Sitzungsverlauf verworfen.
- **REP-4 (SOLL)** Eine Liste zuletzt geöffneter Repositories steht zur Verfügung und kann geleert werden.
- **REP-5 (SOLL)** Der Pfad kann als Kommandozeilenargument übergeben werden.
- **REP-6 (MUSS)** Ist der gewählte Ordner noch kein Repository, kann die Applikation ihn überwachen und das Repository automatisch anzeigen, sobald `git init` ausgeführt wurde.

### 4.1 Sonderfälle

| Fall | Erwartetes Verhalten | Priorität |
|---|---|---|
| Pfad existiert nicht oder kein Repository | Verständliche Meldung, Angebot zum Überwachen (REP-6) | MUSS |
| Leeres Repository ohne Commit | `HEAD` zeigt auf einen noch nicht existierenden Branch, Hinweis „No commits yet“ | MUSS |
| Detached HEAD | `HEAD` zeigt sichtbar direkt auf den Commit, Erklärung wird angeboten | MUSS |
| Laufender Merge, Rebase, Cherry-pick, Revert oder Bisect | Anzeige des Vorgangs, Konfliktdateien werden markiert | MUSS |
| Git lehnt den Zugriff ab (`safe.directory`) | Erklärung der Ursache. Die Applikation ändert die Git-Konfiguration nicht. | MUSS |
| Mehrere unverbundene Wurzel-Commits | Korrekte Darstellung aller Teilgraphen | MUSS |
| Merge mit mehr als zwei Eltern | Korrekte Darstellung aller Kanten | MUSS |
| Linked Worktree (`.git` ist eine Datei) | Korrekte Darstellung, Überwachung auch des gemeinsamen Git-Verzeichnisses | SOLL |
| Bare Repository | Nur Graph, Bereich „Working Directory / Index“ entfällt | SOLL |
| Shallow Clone | Abgeschnittene Historie ist als solche gekennzeichnet | SOLL |
| Submodule | Anzeige als Verweis auf einen Commit, kein Abstieg in das Submodul | SOLL |
| Partial Clone | Fehlende Objekte werden gekennzeichnet und nie nachgeladen | SOLL |
| Repository wird gelöscht oder verschoben | Letzter Zustand bleibt sichtbar, mit deutlicher Meldung | MUSS |

## 5. Historienansicht

### 5.1 Commits

- **HIS-1 (MUSS)** Jeder Commit ist ein Knoten mit Kurz-Hash und erster Zeile der Nachricht.
- **HIS-2 (MUSS)** Kanten sind Pfeile **vom Kind zum Elternteil**, wie in der Datenstruktur von Git. Bei Merge-Commits ist der erste Elternteil unterscheidbar.
- **HIS-3 (MUSS)** Kinder stehen immer auf derselben Seite ihrer Eltern. Die Reihenfolge ist topologisch. Zeitstempel entscheiden nur zwischen gleichwertigen Positionen.
- **HIS-4 (MUSS)** Standardrichtung ist vertikal mit dem neuesten Commit oben. Umschaltbar auf horizontal mit dem neuesten Commit rechts (SOLL).
- **HIS-5 (MUSS)** Das Layout ist deterministisch und stabil: Bei einer Aktualisierung behalten bestehende Commits ihre Spur, soweit die Struktur das zulässt.
- **HIS-6 (SOLL)** Lange lineare Abschnitte ohne Refs können zusammengeklappt werden.

### 5.2 Refs und HEAD

- **REF-1 (MUSS)** Lokale Branches, Remote-Tracking-Branches, Tags und `HEAD` sind Beschriftungen mit Pfeil auf ihr Ziel. Sie unterscheiden sich durch Form und Symbol, nicht nur durch Farbe.
- **REF-2 (MUSS)** `HEAD` zeigt auf die Branch-Beschriftung, im Zustand „detached“ direkt auf den Commit.
- **REF-3 (MUSS)** Mehrere Refs auf demselben Commit sind alle erkennbar.
- **REF-4 (MUSS)** Eine Branch-Farbe ist nur eine Lesehilfe. Der Erklärtext stellt klar, dass Commits in Git keinem Branch gehören.
- **REF-5 (SOLL)** Lightweight und annotated Tags sind unterscheidbar.
- **REF-6 (SOLL)** Arten von Refs sind einzeln ausblendbar.
- **REF-7 (SOLL)** Stash-Einträge werden als eigene Knotenart angezeigt. Ihre interne Struktur ist nur in der Objektansicht sichtbar.

### 5.3 Remote-Stände

- **REM-1 (MUSS)** Remote-Tracking-Branches werden ausschließlich aus lokalen Daten gelesen.
- **REM-2 (MUSS)** Für Branches mit Upstream wird angezeigt, wie viele Commits sie voraus oder zurück sind.
- **REM-3 (MUSS)** Die Anzeige weist darauf hin, dass es sich um den zuletzt bekannten Stand handelt.

### 5.4 Unerreichbare Commits

- **UNR-1 (MUSS)** Unerreichbare Commits können eingeblendet werden. Sie erscheinen blass und gestrichelt.
- **UNR-2 (MUSS)** Wird ein Commit während der Sitzung unerreichbar, bleibt er zunächst sichtbar und wird entsprechend umgestaltet, auch wenn die Anzeige sonst ausgeschaltet ist.
- **UNR-3 (SOLL)** Die Applikation unterscheidet Commits, die der Reflog noch kennt, von solchen, auf die nichts mehr verweist.
- **UNR-4 (SOLL)** Im Detailbereich steht, durch welchen Vorgang der Commit unerreichbar wurde, sofern der Reflog das hergibt.

### 5.5 Detailbereich

- **DET-1 (MUSS)** Für Commits: vollständiger Hash, Nachricht, Autor, Committer, Zeitpunkte, Eltern, Refs und Liste der geänderten Dateien mit Änderungsart.
- **DET-2 (MUSS)** Für Refs: vollständiger Name, Art, Ziel und gegebenenfalls Upstream.
- **DET-3 (MUSS)** Eltern und Refs sind anklickbar.
- **DET-4 (SOLL)** E-Mail-Adressen sind standardmäßig verborgen, damit sie bei Vorführungen nicht sichtbar sind.

## 6. Working Directory und Index

- **WDI-1 (MUSS)** Drei Spalten zeigen Working Directory, Index und letzten Commit (`HEAD`).
- **WDI-2 (MUSS)** Dateien werden als untracked, modified, staged, deleted, renamed oder conflicted gekennzeichnet.
- **WDI-3 (MUSS)** Hat eine Datei vorgemerkte und zusätzliche nicht vorgemerkte Änderungen, erscheint sie in beiden Spalten.
- **WDI-4 (MUSS)** Dateien wandern bei `git add`, `git restore --staged` und `git commit` sichtbar zwischen den Spalten.
- **WDI-5 (SOLL)** Unveränderte Dateien sind einblendbar. Ignorierte Dateien werden nicht angezeigt, ihre Existenz wird erklärt.
- **WDI-6 (SOLL)** Bei mehr als 200 Einträgen je Spalte wird nach Ordnern zusammengefasst.

## 7. Überwachung, Ereignisse und Zeitreise

### 7.1 Überwachung

- **MON-1 (MUSS)** Überwacht werden das Git-Verzeichnis und das Working Directory. Änderungen werden ohne Zutun angezeigt.
- **MON-2 (MUSS)** Dateisystem-Ereignisse sind nur ein Auslöser. Danach wird der Zustand immer neu über Git gelesen und nie aus den Ereignissen abgeleitet.
- **MON-3 (MUSS)** Schnell aufeinanderfolgende Ereignisse werden zusammengefasst: Einlesen nach 200 ms Ruhe, spätestens nach 1 s.
- **MON-4 (MUSS)** Vor und nach dem Einlesen werden `HEAD` und Refs verglichen. Haben sie sich geändert, wird erneut eingelesen, damit kein gemischter Zustand entsteht.
- **MON-5 (MUSS)** Schlägt das Einlesen fehl, bleibt der letzte gültige Zustand sichtbar und der Vorgang wird mit wachsendem Abstand wiederholt.
- **MON-6 (MUSS)** Eine regelmäßige Prüfung (Standard: alle 5 s) gleicht verlorene Ereignisse aus. Sie ist auch der Ersatz, wenn die Überwachung nicht verfügbar ist, z. B. auf Netzlaufwerken oder bei erreichtem inotify-Limit unter Linux. Dieser Zustand wird angezeigt.
- **MON-7 (MUSS)** Lesezugriffe der Applikation lösen keine weitere Aktualisierung aus.
- **MON-8 (SOLL)** Manuelles Aktualisieren mit `F5`.

### 7.2 Ereignisse

- **EVT-1 (MUSS)** Aus dem Vergleich zweier Zustände werden Ereignisse in einfachem Englisch erzeugt und mit Zeitpunkt protokolliert.
- **EVT-2 (MUSS)** Ein Klick auf ein Ereignis hebt die betroffenen Elemente hervor und öffnet den zugehörigen Zustand.
- **EVT-3 (MUSS)** Ist die Ursache nicht eindeutig, beschreibt das Protokoll nur die beobachtete Wirkung. Es werden keine Befehle geraten.
- **EVT-4 (SOLL)** Der Reflog dient als Quelle für die Ursache, z. B. `commit (amend)`, `rebase`, `reset` oder `merge`.

| Beobachtete Änderung | Beispieltext |
|---|---|
| Neuer Commit, Branch folgt | `New commit a1b2c3. Branch main moved from 0718aa to a1b2c3.` |
| Branch bewegt sich auf vorhandenen Nachfahren | `Branch main was fast-forwarded to d4e5f6.` |
| Commit durch amend ersetzt | `Commit 0718aa was replaced by b2c3d4. The old commit still exists but is unreachable.` |
| Rebase | `3 commits were recreated with new hashes on top of a1b2c3.` |
| Branch zurückgesetzt | `Branch main moved back to 9bc0de. 2 commits became unreachable.` |
| Branch erstellt oder gelöscht | `Branch feature was created at a1b2c3.` |
| HEAD gewechselt | `HEAD now points to branch feature.` |
| HEAD detached | `HEAD now points directly to commit 9bc0de (detached).` |
| Remote-Tracking-Branch aktualisiert | `origin/main now points to d4e5f6 (last known state of the remote).` |
| Datei vorgemerkt | `notes.txt was added to the index.` |
| Objekte entfernt | `4 unreachable objects were removed from the repository.` |

### 7.3 Animation

- **ANI-1 (MUSS)** Neue Commits erscheinen, Refs gleiten zum neuen Ziel, unerreichbare Commits verblassen. Geänderte Elemente werden kurz hervorgehoben.
- **ANI-2 (MUSS)** Ein Übergang dauert standardmäßig höchstens 800 ms. Trifft währenddessen ein neuer Zustand ein, endet die Animation sofort im aktuellen Zustand.
- **ANI-3 (MUSS)** Animationen sind abschaltbar. Die Systemeinstellung für reduzierte Bewegung wird berücksichtigt, soweit verfügbar.
- **ANI-4 (SOLL)** Bei mehr als 50 gleichzeitig geänderten Elementen wird nur überblendet.

### 7.4 Zeitreise

- **TIM-1 (MUSS)** Jeder erkannte neue Zustand wird für die Dauer der Sitzung gespeichert und ist über die Zeitleiste aufrufbar.
- **TIM-2 (MUSS)** Vor- und Zurückspringen zum benachbarten Zustand ist per Tastatur möglich und wird animiert.
- **TIM-3 (MUSS)** Der Verlaufsmodus ist deutlich vom Live-Modus unterscheidbar. Ein Klick auf „LIVE“ führt zurück.
- **TIM-4 (MUSS)** Im Verlaufsmodus läuft die Überwachung weiter. Neue Zustände werden angekündigt, wechseln aber nicht die Anzeige.
- **TIM-5 (MUSS)** Die Zeitreise verändert nur die Anzeige. Die Oberfläche macht klar, dass das Repository selbst nicht zurückgesetzt wird.
- **TIM-6 (MUSS)** Commits, Refs, Dateistatus und bereits geladene Objekt-Metadaten bleiben auch dann darstellbar, wenn Git die Objekte inzwischen entfernt hat. Nicht gespeicherte Inhalte werden als „no longer available“ gekennzeichnet.
- **TIM-7 (SOLL)** Höchstens 500 Zustände werden gehalten. Danach entfallen die ältesten, mit Hinweis.
- **TIM-8 (KANN)** Speichern und Laden einer aufgezeichneten Sitzung.

Die Zeitreise umfasst nur **beobachtete** Zustände. Mehrere Git-Befehle in sehr kurzer Folge, z. B. in einem Skript, können zu einem Zustand zusammenfallen.

## 8. Objektansicht

Die Objektansicht ergänzt den Commit-Graphen um die übrigen Teile des internen gerichteten azyklischen Graphen von Git. So wird sichtbar, dass Historie und Objekte ein gemeinsamer Graph sind. Sie ist ein fester Bestandteil der Applikation, wird aber nur auf Wunsch angezeigt, weil der Objektgraph schon bei etwas größeren Repositories unübersichtlich wird.

```text
   o  d4e5f6  Add login ---> [tree 66f0a1] --main.c----> (blob 7898ab)
   |                                       \-src-------> [tree 0858cd] --> ...
   |
   o  9bc0de  Initial commit
```

- **OBJ-0 (MUSS)** Die Objektansicht ist nach dem Öffnen eines Repositories ausgeschaltet. Sie kann jederzeit mit einem Klick oder Tastendruck ein- und ausgeschaltet werden. Solange sie ausgeschaltet ist, erscheinen keine Trees und Blobs im Graphen.
- **OBJ-1 (MUSS)** Commit, Tree, Blob und annotated Tag sind eigene Knotenarten mit unterschiedlicher Form und Kurz-Hash.
- **OBJ-2 (MUSS)** Kanten entsprechen den gespeicherten Verweisen: Commit zu Eltern und Tree, Tree zu Trees und Blobs, Tag zu Zielobjekt. Datei- und Ordnernamen stehen an der **Kante**, weil sie im Tree und nicht im Blob gespeichert sind.
- **OBJ-3 (MUSS)** Jedes Objekt erscheint genau einmal. Mehrfach verwendete Trees und Blobs haben mehrere eingehende Kanten.
- **OBJ-4 (MUSS)** Standardmäßig erscheinen Objekte nur für den ausgewählten Commit. Zunächst wird der Wurzel-Tree des ausgewählten Commits mit seinen direkten Einträgen angezeigt, weitere Trees werden einzeln auf- und zugeklappt.
- **OBJ-11 (MUSS)** Trees und Blobs stehen seitlich neben dem Commit-Graphen, bei horizontaler Richtung darunter. Commits behalten ihre Spur und Reihenfolge. Nur die Abstände zwischen ihnen dürfen wachsen.
- **OBJ-12 (SOLL)** Commits können angeheftet werden, damit die Objekte mehrerer Commits gleichzeitig sichtbar bleiben. Von ihnen gemeinsam verwendete Objekte erscheinen gemäß OBJ-3 nur einmal.
- **OBJ-5 (SOLL)** Bei insgesamt bis zu 300 Objekten können die Objekte aller Commits auf einmal aufgeklappt werden.
- **OBJ-6 (SOLL)** Zwei angeheftete Commits sind vergleichbar: gemeinsame und neue Objekte werden unterschiedlich hervorgehoben.
- **OBJ-7 (MUSS)** Der Index ist als eigener Knoten mit Verweisen auf Blobs einblendbar. Damit wird erkennbar, dass `git add` bereits ein Blob erzeugt.
- **OBJ-8 (MUSS)** Unerreichbare Objekte sind einblendbar, etwa Blobs aus überschriebenen Vormerkungen. Gehören sie zu keinem angezeigten Commit, stehen sie in einem eigenen, beschrifteten Bereich am Rand des Graphen.
- **OBJ-9 (MUSS)** Der Detailbereich zeigt Typ, Größe, vollständigen Hash und lesbaren Inhalt. Textinhalte werden bis 100 KB angezeigt, Binärinhalte nur mit ihrer Größe.
- **OBJ-10 (SOLL)** Submodul-Einträge werden als Verweis auf einen externen Commit dargestellt.

Packfiles und Delta-Kompression sind nicht Teil der Darstellung. Die Erklärung weist darauf hin, dass sie nur die Speicherung und nicht das logische Modell betreffen.

## 9. Lernunterstützung

- **LRN-1 (MUSS)** Zu jedem ausgewählten Element gibt es im Detailbereich einen kurzen Abschnitt „What is this?“, der sich auf das konkrete Element bezieht.
- **LRN-2 (MUSS)** Eine Legende erklärt alle Formen, Linien und Farben.
- **LRN-3 (MUSS)** Ohne geöffnetes Repository zeigt eine Startseite, wie man beginnt.
- **LRN-4 (SOLL)** Ein Glossar erklärt die Git-Begriffe. Begriffe in Erklärtexten verweisen darauf.
- **LRN-5 (SOLL)** Zu jeder Ereignisart gibt es eine ausführlichere Erklärung.
- **LRN-6 (SOLL)** Erklärungen sind abschaltbar.
- **LRN-7 (SOLL)** Erklärungen dürfen Git-Befehle nennen, die Applikation führt sie aber nie aus.

Alle Texte funktionieren ohne Internetverbindung.

## 10. Nicht-funktionale Anforderungen

### 10.1 Garantierter Lesezugriff

- **RO-1 (MUSS)** Die Applikation schreibt weder in das Git-Verzeichnis noch in das Working Directory noch in eine Git-Konfiguration.
- **RO-2 (MUSS)** Es werden nur Befehle einer festen Positivliste ausgeführt. Der Aufruf erfolgt ohne Shell mit einzelnen Argumenten.
- **RO-3 (MUSS)** Alle Aufrufe setzen `GIT_OPTIONAL_LOCKS=0`. Ohne diese Einstellung schreibt `git status` die Index-Datei neu. Das wurde mit Git 2.33 unter Windows nachgestellt, mit der Einstellung blieb die Datei unverändert.
- **RO-4 (MUSS)** Es finden keine Netzwerkzugriffe statt. `GIT_TERMINAL_PROMPT=0` und `GIT_NO_LAZY_FETCH=1` sind gesetzt. Unterstützt die installierte Git-Version das Verhindern des Nachladens nicht, ist die Objektansicht für Partial Clones deaktiviert.
- **RO-5 (MUSS)** Ein automatischer Test vergleicht Inhalte und Zeitstempel des gesamten Repositories vor und nach der Nutzung aller Funktionen.

### 10.2 Leistung

Referenz: Notebook mit 4 Kernen, 8 GB RAM und SSD, Repository mit 1.000 Commits, 50 Refs und 1.000 Dateien.

| Kennzahl | Zielwert |
|---|---|
| Programmstart bis zur Bedienbarkeit | höchstens 3 s |
| Öffnen bis zur vollständigen Historienansicht | höchstens 2 s |
| Änderung im Repository bis zum Beginn der Anzeige | höchstens 1 s, typisch unter 500 ms |
| Zoomen und Verschieben | mindestens 30 Bilder pro Sekunde |
| Arbeitsspeicher | höchstens 500 MB |

- **PER-1 (MUSS)** Git-Aufrufe und Layoutberechnung blockieren die Oberfläche nicht.
- **PER-2 (MUSS)** Bei mehr als 2.000 Commits werden nur die 2.000 neuesten geladen. Ein Hinweis nennt die Einschränkung. Der Wert ist einstellbar.

### 10.3 Plattformen

| Plattform | Mindeststand | Architektur | Paket |
|---|---|---|---|
| Windows | Windows 10 22H2 | x64, Arm64 (SOLL) | ZIP |
| macOS | Älteste von der .NET-Version unterstützte Version | Arm64, x64 | ZIP mit `.app` |
| Linux | Ubuntu 22.04 LTS oder vergleichbar, X11 oder XWayland | x64 | AppImage und `tar.gz` |

- **PLT-1 (MUSS)** Die Pakete enthalten die .NET-Laufzeit und starten ohne Installation und ohne Adminrechte.
- **PLT-2 (MUSS)** Git ab Version 2.30 ist Voraussetzung. Fehlt Git oder ist es zu alt, erklärt die Applikation die Installation je Plattform.
- **PLT-3 (MUSS)** Git wird über `PATH` und übliche Installationsorte gesucht. Das ist vor allem unter macOS nötig, weil grafisch gestartete Programme den `PATH` der Shell nicht übernehmen. Der Pfad ist einstellbar.

### 10.4 Barrierefreiheit

- **ACC-1 (MUSS)** Keine Information wird nur über Farbe vermittelt. Die Farbpalette ist für verbreitete Farbsehschwächen geeignet.
- **ACC-2 (MUSS)** Textkontrast nach WCAG 2.2 AA.
- **ACC-3 (SOLL)** Elemente im Graphen sind per Tastatur ansteuerbar und haben zugängliche Namen.

### 10.5 Sicherheit und Datenschutz

- **SEC-1 (MUSS)** Keine Telemetrie, keine automatische Suche nach Updates.
- **SEC-2 (MUSS)** Inhalte aus dem Repository werden nur als Text angezeigt und nie als Markup interpretiert oder ausgeführt.
- **SEC-3 (MUSS)** Von Git konfigurierbare Hilfsprogramme werden soweit möglich unterdrückt, u. a. mit `-c core.fsmonitor=false`, `--no-ext-diff` und `--no-textconv`.
- **SEC-4 (MUSS)** Die Dokumentation nennt das Restrisiko: `git status` kann im Repository konfigurierte Filter ausführen, genau wie beim Aufruf im Terminal.
- **SEC-5 (MUSS)** Einstellungen und Protokolldateien liegen nur im Benutzerprofil. Protokolldateien enthalten keine Dateiinhalte und keine Commit-Nachrichten.

## 11. Technisches Konzept

### 11.1 Architektur

Vorgesehen sind .NET 10 (LTS) und die aktuelle stabile Version von Avalonia.

| Komponente | Aufgabe | Abhängig von |
|---|---|---|
| `GitVisualizer.Core` | Datenmodell, Zustandsvergleich, Ereignisse, Verlauf, Graph-Layout | – |
| `GitVisualizer.Git` | Git-Aufrufe, Parser, Überwachung | Core |
| `GitVisualizer.App` | Avalonia-Oberfläche, Zeichnen, Animation, Texte | Core, Git |

`Core` kennt weder Git-Prozesse noch Oberfläche und ist dadurch vollständig automatisiert testbar. Der Git-Zugriff liegt hinter einer Schnittstelle, die nur lesende Operationen enthält. Der Graph wird als eigenes Zeichenelement umgesetzt, nicht als ein Steuerelement pro Commit.

```text
Dateisystem -> Überwachung -> Einlesen (git) -> Zustand -> Vergleich -> Ereignisse
                                                  |                         |
                                                  +-> Verlauf -> Layout -> Anzeige
```

### 11.2 Datenmodell

| Typ | Wesentliche Inhalte |
|---|---|
| `RepositorySnapshot` | Nummer, Zeitpunkt, HEAD, Refs, Commits, Index, Dateistatus, laufender Vorgang |
| `Commit` | Hash, Eltern, Tree, Autor, Committer, Nachricht, Erreichbarkeit |
| `Ref` | Vollständiger Name, Art, Ziel, Tag-Objekt, Upstream |
| `HeadState` | Branch, detached oder noch nicht existierender Branch |
| `FileStatus` | Pfad, Zustand im Index, Zustand im Working Directory, alter Pfad |
| `GitObject` | Hash, Typ, Größe, Verweise |
| `RepositoryEvent` | Art, betroffene Elemente, Ursache, Zustand davor und danach |

Zustände sind unveränderlich und teilen sich unveränderte Commits und Objekte. Hashes werden mit variabler Länge behandelt, damit SHA-1 und SHA-256 funktionieren.

### 11.3 Verwendete Git-Befehle

| Zweck | Befehl |
|---|---|
| Repository erkennen | `git rev-parse` |
| Git-Version | `git version` |
| Refs, Upstreams | `git for-each-ref` |
| HEAD | `git symbolic-ref` (nur mit einem Argument, also lesend) |
| Commits, auch aus dem Reflog | `git rev-list` oder `git log` mit `--all --reflog` |
| Geänderte Dateien eines Commits | `git diff-tree` |
| Dateistatus | `git status --porcelain=v2 --branch -z` |
| Index-Einträge | `git ls-files --stage -z` |
| Objekte | `git cat-file --batch`, `--batch-check`, `--batch-all-objects` |
| Reflog-Einträge | `git reflog show` |

- Es werden nur maschinenlesbare Formate verwendet, wenn möglich mit NUL-Trennung. `LC_ALL=C` verhindert übersetzte Ausgaben.
- `git rev-list --all` berücksichtigt auch `HEAD`. Commits im Zustand „detached HEAD“ sind damit erfasst (mit Git 2.33 geprüft).
- `--no-replace-objects` stellt sicher, dass die tatsächlich gespeicherten Verweise angezeigt werden.
- Die Erreichbarkeit berechnet die Applikation selbst aus Refs und `HEAD`. Der Reflog gilt dabei nicht als Ausgangspunkt. Objekte, auf die nur der Index verweist, werden als vorgemerkt und nicht als unerreichbar gekennzeichnet. `git fsck` ist dafür nicht nötig.
- Ungültige UTF-8-Zeichen in Pfaden und Nachrichten dürfen nicht zum Abbruch führen.

### 11.4 Risiken

| Risiko | Maßnahme |
|---|---|
| Zwischenzustände während langer Git-Operationen | MON-3 und MON-4, laufende Vorgänge kennzeichnen |
| Layout springt bei Aktualisierungen | Früher Prototyp mit Rebase- und Merge-Szenarien |
| Prozessstart unter Windows ist langsam | Aufrufe bündeln, `cat-file --batch` als dauerhafter Prozess |
| Dauerhafter Prozess sperrt Packfiles und stört `git gc` unter Windows | Prozess nach kurzer Leerlaufzeit beenden, Szenario testen |
| Unsignierte Pakete werden unter macOS und Windows gewarnt oder blockiert | Anleitung zum ersten Start (O-2) |
| Objektansicht wird unübersichtlich | Standardmäßig ausgeschaltet, Objekte nur für ausgewählte Commits |
| Aufgeklappte Objekte stören das Layout des Commit-Graphen | Getrennte Bereiche (OBJ-11), Prüfung bereits im Prototyp |

### 11.5 Sprache

- **LNG-1 (MUSS)** Der Quellcode ist durchgängig auf Englisch verfasst. Das umfasst alle Bezeichner, auch in Tests und Skripten.
- **LNG-2 (MUSS)** Kommentare im Quellcode sind auf Englisch verfasst.
- **LNG-3 (MUSS)** Alle Texte der Benutzeroberfläche sind auf Englisch verfasst (siehe UI-5), einschließlich Meldungen, Ereignistexten, Erklärungen und Glossar.
- **LNG-4** Die Spezifikation ist auf Deutsch verfasst.

## 12. Qualitätssicherung und Umsetzung

### 12.1 Tests

- **Modultests** für Parser, Zustandsvergleich, Ereignisse und Layout.
- **Integrationstests** mit Repositories, die per Skript erzeugt werden, auf allen drei Plattformen in der CI. Getestet wird mit der ältesten unterstützten und einer aktuellen Git-Version.
- **Test des Lesezugriffs** nach RO-5 bei jedem Build.
- **Usability-Test** mit mindestens fünf Personen ohne Git-Erfahrung vor Version 1.0.

### 12.2 Abnahmeszenarien

Jedes Szenario wird im Terminal ausgeführt, während die Applikation geöffnet ist. Die Anzeige muss ohne Zutun innerhalb von 1 s folgen.

| Nr. | Aktion | Erwartete Anzeige |
|---|---|---|
| A1 | `git init` in einem überwachten Ordner | Leeres Repository, `HEAD` zeigt auf einen noch nicht existierenden Branch |
| A2 | Datei anlegen, `git add`, `git commit` | Datei wandert durch die Spalten, erster Commit und Branch erscheinen |
| A3 | `git switch -c feature`, zwei Commits | Nur `feature` und `HEAD` bewegen sich, `main` bleibt stehen |
| A4 | Fast-Forward-Merge | `main` bewegt sich, kein neuer Commit |
| A5 | Merge mit divergierten Branches | Neuer Commit mit zwei Eltern, erster Elternteil erkennbar |
| A6 | Merge mit Konflikt | Laufender Merge und Konfliktdateien sichtbar, danach aufgelöst |
| A7 | `git commit --amend` | Neuer Commit, alter Commit wird als unerreichbar dargestellt |
| A8 | `git rebase main` | Neue Commits mit neuen Hashes, alte Commits bleiben blass sichtbar |
| A9 | `git reset --hard HEAD~2` | Branch springt zurück, zwei Commits werden unerreichbar |
| A10 | `git switch --detach <hash>` | `HEAD` zeigt direkt auf den Commit, Erklärung verfügbar |
| A11 | `git fetch` | `origin/main` bewegt sich, `main` nicht, Rückstand wird angezeigt |
| A12 | Datei vormerken, ändern, erneut vormerken | Eingeschaltete Objektansicht zeigt zwei Blobs: auf den neuen verweist der Index, der alte ist unerreichbar |
| A13 | Zwei Dateien mit gleichem Inhalt committen | Ein Blob mit zwei eingehenden, unterschiedlich benannten Kanten |
| A14 | Nach A8 in der Zeitleiste zurückspringen | Zustand vor dem Rebase, das Repository bleibt unverändert |
| A15 | `git gc` bei geöffneter Applikation | Läuft ohne Fehler durch, die Darstellung bleibt korrekt |

### 12.3 Etappen

| Etappe | Inhalt | Ergebnis |
|---|---|---|
| M0 | Prototyp für Git-Zugriff, Überwachung und stabiles Layout einschließlich aufgeklappter Objekte | Größte technische Risiken geklärt |
| M1 | Repository öffnen, Historienansicht, Refs, `HEAD`, Details | Statische Anzeige nutzbar |
| M2 | Überwachung, Ereignisse, Animation, unerreichbare Commits | Live-Demo möglich |
| M3 | Working Directory, Index, Remote-Stände | Täglicher Arbeitsablauf vollständig sichtbar |
| M4 | Zeitreise, Präsentationsmodus, Lernunterstützung | Beide Einsatzszenarien abgedeckt |
| M5 | Objektansicht | Interne Struktur sichtbar |
| M6 | Pakete, Usability-Test, Dokumentation | Version 1.0 |

Alle Etappen einschließlich der Objektansicht gehören zum Umfang von Version 1.0.

## 13. Entscheidungen und offene Punkte

### 13.1 Offen

Derzeit keine.

### 13.2 Entschieden am 2026-12-13

| ID | Frage | Entscheidung |
|---|---|---|
| O-1 | Open-Source-Lizenz | MIT |
| O-2 | Kostenpflichtige Signierung für macOS und Windows | Nein, stattdessen Anleitung zum ersten Start |
| O-3 | Objektansicht in Version 1.0 | Ja, verpflichtend. Nur die Anzeige ist optional (OBJ-0). |
| O-4 | Standardrichtung des Graphen | Vertikal, neuester Commit oben |
| O-5 | Zwei Repositories nebeneinander | Nein, die Applikation kann aber zweimal gestartet werden |
| O-6 | Sitzungen speichern und wiedergeben | Nein, spätere Erweiterung (TIM-8) |
| O-7 | Zeilenweise Diffs | Nicht in Version 1.0 |
| O-8 | Mitgeliefertes Beispiel-Repository | Nein, die Startseite nennt passende Befehle |
| O-9 | Termin oder Vorgaben der Institution | Keine |
| O-10 | Erscheinung der eingeschalteten Objektansicht | Als Ergänzung im Commit-Graphen, beschränkt auf ausgewählte Commits |
