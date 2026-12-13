# GitVisualizer – Spezifikation

| | |
|---|---|
| Version | 0.9 (Entwurf) |
| Datum | 2026-12-13 |
| Status | Zur Abstimmung, offener Punkt siehe [Abschnitt 13](#13-entscheidungen-und-offene-punkte) |

## 1. Überblick

### 1.1 Ziel

GitVisualizer ist eine Desktop-Applikation für Windows, Linux und macOS, die die Struktur eines lokalen Git-Repositories graphisch darstellt. Sie richtet sich an Personen ohne Git-Erfahrung. Während jemand im Terminal oder in einer IDE mit Git arbeitet, zeigt die Applikation daneben, was sich im Repository verändert.

Die Applikation ist ein reines Anzeigewerkzeug. Sie löst keine Git-Aktionen aus und verändert das Repository nicht. Sie liest ausschließlich die Daten im Git-Verzeichnis (`.git`) und führt dafür keine Git-Befehle aus.

### 1.2 Lernziele

Die Darstellung soll folgende Konzepte verständlich machen. Jede Funktion muss mindestens eines davon unterstützen.

| ID | Konzept |
|---|---|
| L1 | Ein Commit ist ein unveränderlicher Schnappschuss und verweist auf seine Eltern. |
| L2 | Ein Branch ist nur ein beweglicher Zeiger auf einen Commit. |
| L3 | `HEAD` zeigt auf den aktuellen Branch oder direkt auf einen Commit (detached HEAD). |
| L4 | Änderungen gelangen über den Index in einen Commit. Der vorgelagerte Schritt im Working Directory wird erklärt, aber nicht dargestellt. |
| L5 | Merge, Fast-Forward und Rebase führen zu unterschiedlichen Graphstrukturen. |
| L6 | `origin/main` ist der zuletzt bekannte Stand des Remotes, nicht dessen aktueller Stand. |
| L7 | `amend`, `rebase` und `reset` löschen Commits nicht sofort, sondern machen sie unerreichbar. |
| L8 | Git speichert Inhalte als Objekte (Commit, Tree, Blob, Tag), die über ihren Hash adressiert und wiederverwendet werden. |

### 1.3 Einsatzszenarien

Beide Szenarien sind gleichwertig.

- **Live-Demo:** Eine Lehrperson führt Git-Befehle am Beamer vor. Die Applikation läuft neben dem Terminal. Wichtig sind eine große Darstellung und klar sichtbare Änderungen.
- **Selbststudium:** Lernende arbeiten allein an Übungen. Wichtig sind Erklärungen zu allen sichtbaren Elementen und verständliche Meldungen.

### 1.4 Nicht-Ziele

- Ausführen von Git-Aktionen (commit, checkout, merge, fetch, push usw.)
- Netzwerkzugriffe jeder Art, auch keine Abfrage von Remotes
- Ersatz für einen vollwertigen Git-Client
- Analyse sehr großer Repositories
- Anzeige des Working Directory, also neuer oder geänderter Dateien vor `git add`
- Zeilenweise Darstellung von Änderungen (Diff) in Version 1.0
- Übungsaufgaben, Quiz oder Lernfortschritt
- Anzeige früherer Zustände des Repositories (Zeitreise) und Aufzeichnung von Sitzungen

### 1.5 Getroffene Entscheidungen

| Thema | Entscheidung |
|---|---|
| Technologie | C# / .NET mit Avalonia |
| Git-Zugriff | Eigener Leser in C# für die Daten im Git-Verzeichnis, keine Ausführung von Git-Befehlen |
| Datenquelle | Nur das Git-Verzeichnis, das Working Directory wird weder gelesen noch überwacht |
| Repository-Größe | Flüssig bis ca. 1.000 Commits |
| Änderungen | Animation und Ereignisliste, dargestellt wird immer nur der aktuelle Zustand |
| Objektansicht | Fester Bestandteil von Version 1.0, bei Bedarf einschaltbare Ergänzung im Commit-Graphen |
| Graph-Richtung | Standardmäßig vertikal, neuester Commit oben |
| Sprache | Oberfläche, Quellcode und Kommentare auf Englisch, Spezifikation auf Deutsch (Abschnitt 11.5) |
| Verteilung | Open Source (MIT-Lizenz), Archiv je Plattform ohne kostenpflichtige Signatur über GitHub Releases |
| Verwendung | Einmal auf dem Rechner bereitgestellt, nacheinander für beliebige Repositories nutzbar |
| Einstellungen | Im Unterverzeichnis `.gitvisualizer` des Benutzerverzeichnisses |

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
| Git-Verzeichnis | Verzeichnis mit den Daten des Repositories, normalerweise `.git`, bei Bare Repositories das Repository selbst |
| Vorgemerkt (staged) | Inhalt im Index, der vom letzten Commit abweicht |

## 3. Bedienoberfläche

### 3.1 Aufbau

```text
+--------------------------------------------------------------------------+
| [Open...] [C:\demo\my-repo         v]          [ ] Objects | Present | ? |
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
| Index (Staged)                     | Last Commit (HEAD)                  |
| A notes.txt   M main.c             | main.c   README.md                  |
+--------------------------------------------------------------------------+
| Events  14:02:11  Branch main moved from 0718aa to a1b2c3 (merge)        |
+--------------------------------------------------------------------------+
```

Die Skizze legt die Bereiche fest, nicht die endgültige Gestaltung.

- **UI-1 (MUSS)** Das Hauptfenster enthält die Graph-Ansicht, den Detailbereich, den Bereich „Index / Last Commit“ und die Ereignisliste.
- **UI-2 (MUSS)** Alle Bereiche außer der Graph-Ansicht sind ein- und ausblendbar. Ihre Größe ist veränderbar.
- **UI-3 (MUSS)** Es gibt genau eine Graph-Ansicht. Standardmäßig zeigt sie die Historie (Abschnitt 5). Die Objektansicht (Abschnitt 8) ergänzt sie bei Bedarf um Trees und Blobs. Auswahl, Zoom und Bildausschnitt bleiben beim Ein- und Ausschalten erhalten.
- **UI-4 (MUSS)** Die Applikation enthält keine Bedienelemente, die wie Git-Aktionen wirken. Das Verschieben von Elementen im Graphen per Maus ist nicht möglich.
- **UI-5 (MUSS)** Die Oberfläche ist Englisch. Fachbegriffe entsprechen der offiziellen Git-Dokumentation.
- **UI-6 (SOLL)** Helles und dunkles Farbschema, standardmäßig nach Systemeinstellung.
- **UI-7 (SOLL)** Einstellungen wie Fenstergröße, Bereichsaufteilung, Anzeigeoptionen und die Liste zuletzt geöffneter Repositories werden gespeichert. Dafür gelten die Regeln in Abschnitt 3.4.
- **UI-8 (SOLL)** Export der aktuellen Graph-Ansicht als PNG oder SVG. Den Speicherort wählt die Nutzerin oder der Nutzer in einem Dialog.

### 3.2 Navigation

- **NAV-1 (MUSS)** Zoomen, Verschieben, „Fit to window“ und „Go to HEAD“.
- **NAV-2 (MUSS)** Ein Klick wählt ein Element aus und zeigt Details. Vorfahren des ausgewählten Commits werden hervorgehoben.
- **NAV-3 (KANN)** Suche nach Hash-Präfix, Commit-Nachricht, Autor und Ref-Name.
- **NAV-4 (SOLL)** Alle Funktionen sind per Tastatur erreichbar.
- **NAV-5 (SOLL)** Hashes und Refs können in die Zwischenablage kopiert werden.

### 3.3 Präsentationsmodus

- **PRE-1 (MUSS)** Ein Tastendruck schaltet den Präsentationsmodus um: größere Schrift und Knoten, stärkere Linien, nur Graph-Ansicht und letztes Ereignis.
- **PRE-2 (MUSS)** Die Skalierung der Oberfläche ist unabhängig vom Zoom des Graphen einstellbar (100 % bis 250 %).
- **PRE-3 (SOLL)** Das Fenster kann im Vordergrund gehalten werden, sofern die Plattform das zulässt.
- **PRE-4 (SOLL)** Die Darstellung bleibt bei 640 px Fensterbreite benutzbar, damit ein Terminal daneben Platz hat.
- **PRE-5 (SOLL)** Die Animationsgeschwindigkeit ist einstellbar.

### 3.4 Speicherung der Einstellungen

Die folgenden Anforderungen gelten, wenn UI-7 umgesetzt wird.

- **SET-1 (MUSS)** Einstellungen werden im Unterverzeichnis `.gitvisualizer` des Benutzerverzeichnisses gespeichert, also unter `%USERPROFILE%\.gitvisualizer` (Windows) oder `~/.gitvisualizer` (Linux, macOS). Sie gelten für alle Repositories. Weder das Repository noch das Verzeichnis der Applikation wird als Speicherort verwendet.
- **SET-2 (MUSS)** Die Einstellungen stehen in der Datei `settings.json`. Falls notwendig, können im selben Verzeichnis weitere Dateien gespeichert werden.
- **SET-3 (MUSS)** Das Verzeichnis wird bei Bedarf angelegt und Änderungen werden automatisch gespeichert. Dateien werden dabei vollständig ersetzt, damit sie bei einem Abbruch nicht beschädigt werden. Ohne Datei gelten die Standardwerte, ungültige oder unbekannte Werte werden ignoriert.
- **SET-4 (MUSS)** Ist das Speichern nicht möglich, gelten Änderungen nur bis zum Beenden. Die Applikation weist einmal darauf hin und bleibt sonst voll nutzbar.

Laufen zwei Instanzen gleichzeitig, gilt die zuletzt gespeicherte Änderung.

## 4. Repository öffnen

- **REP-1 (MUSS)** Der Pfad kann eingegeben, über einen Ordnerdialog gewählt oder per Drag-and-drop übergeben werden.
- **REP-2 (MUSS)** Liegt der Pfad in einem Unterordner eines Repositories, wird dessen Wurzel verwendet und angezeigt.
- **REP-3 (MUSS)** Es ist immer genau ein Repository geöffnet. Die Applikation wird einmal auf dem Rechner bereitgestellt und kann nacheinander beliebige Repositories an beliebigen Orten anzeigen.
- **REP-4 (MUSS)** Zwischen Repositories kann ohne Neustart gewechselt werden. Eine Auswahlliste in der Kopfzeile zeigt die zuletzt geöffneten Repositories, ein Wechsel benötigt höchstens zwei Klicks und ist auch per Tastatur möglich.
- **REP-7 (MUSS)** Beim Wechsel endet die Überwachung des bisherigen Repositories. Auswahl und Ereignisliste werden geleert und die Objektansicht wird ausgeschaltet. Allgemeine Anzeigeeinstellungen bleiben erhalten. Scheitert das Öffnen, bleibt das bisherige Repository angezeigt.
- **REP-8 (SOLL)** Die Liste umfasst höchstens 20 Einträge. Nicht mehr vorhandene Repositories sind gekennzeichnet. Einträge können einzeln oder gesamt entfernt werden. Über einen Neustart hinweg bleibt die Liste erhalten, wenn UI-7 umgesetzt ist.
- **REP-5 (SOLL)** Der Pfad kann als Kommandozeilenargument übergeben werden.
- **REP-6 (MUSS)** Nur bestehende Git-Repositories können geöffnet werden. Ist der gewählte Ordner keines, zeigt die Applikation eine Fehlermeldung. Sie wartet nicht darauf, dass dort ein Repository entsteht.

### 4.1 Sonderfälle

| Fall | Erwartetes Verhalten | Priorität |
|---|---|---|
| Pfad existiert nicht oder ist kein Repository | Verständliche Fehlermeldung (REP-6), ein bereits geöffnetes Repository bleibt angezeigt (REP-7) | MUSS |
| Leeres Repository ohne Commit | `HEAD` zeigt auf einen noch nicht existierenden Branch, Hinweis „No commits yet“ | MUSS |
| Detached HEAD | `HEAD` zeigt sichtbar direkt auf den Commit, Erklärung wird angeboten | MUSS |
| Laufender Merge, Rebase, Cherry-pick, Revert oder Bisect | Anzeige des Vorgangs, Konfliktdateien werden markiert | MUSS |
| Keine Leseberechtigung für das Git-Verzeichnis | Erklärung der Ursache | MUSS |
| Beschädigte oder unvollständige Daten | Lesbare Teile werden angezeigt, fehlende Objekte gekennzeichnet, kein Absturz | MUSS |
| Nicht unterstütztes Repository-Format | Verständliche Meldung statt unvollständiger Anzeige (FMT-1) | MUSS |
| Mehrere unverbundene Wurzel-Commits | Korrekte Darstellung aller Teilgraphen | MUSS |
| Merge mit mehr als zwei Eltern | Korrekte Darstellung aller Kanten | MUSS |
| Linked Worktree (`.git` ist eine Datei) | Korrekte Darstellung, Überwachung auch des gemeinsamen Git-Verzeichnisses | SOLL |
| Bare Repository | Nur Graph, Bereich „Index / Last Commit“ entfällt | SOLL |
| Klon mit gemeinsam genutzten Objekten (`alternates`) | Objekte werden auch aus dem verwiesenen Verzeichnis gelesen | SOLL |
| Shallow Clone |
| Submodule | Anzeige als Verweis auf einen Commit, kein Abstieg in das Submodul | SOLL |
| Partial Clone | Fehlende Objekte werden gekennzeichnet und nie nachgeladen. Die Historie bleibt nutzbar. | SOLL |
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
- **REM-2 (MUSS)** Für Branches mit Upstream wird angezeigt, wie viele Commits sie voraus oder zurück sind. Der Upstream wird aus der Konfiguration im Git-Verzeichnis gelesen.
- **REM-3 (MUSS)** Die Anzeige weist darauf hin, dass es sich um den zuletzt bekannten Stand handelt.

### 5.4 Unerreichbare Commits

- **UNR-1 (MUSS)** Unerreichbare Commits können eingeblendet werden. Sie erscheinen blass und gestrichelt.
- **UNR-2 (MUSS)** Wird ein Commit während der Sitzung unerreichbar, bleibt er zunächst sichtbar und wird entsprechend umgestaltet, auch wenn die Anzeige sonst ausgeschaltet ist.
- **UNR-3 (SOLL)** Die Applikation unterscheidet Commits, die der Reflog noch kennt, von solchen, auf die nichts mehr verweist.
- **UNR-4 (SOLL)** Im Detailbereich steht, durch welchen Vorgang der Commit unerreichbar wurde, sofern der Reflog das hergibt.

### 5.5 Detailbereich

- **DET-1 (MUSS)** Für Commits: vollständiger Hash, Nachricht, Autor, Committer, Zeitpunkte, Eltern, Refs und Liste der geänderten Dateien mit Änderungsart im Vergleich zum ersten Elternteil. Für Umbenennungen gilt IDX-5.
- **DET-2 (MUSS)** Für Refs: vollständiger Name, Art, Ziel und gegebenenfalls Upstream.
- **DET-3 (MUSS)** Eltern und Refs sind anklickbar.
- **DET-4 (SOLL)** E-Mail-Adressen sind standardmäßig verborgen, damit sie bei Vorführungen nicht sichtbar sind.

## 6. Index und letzter Commit

- **IDX-1 (MUSS)** Zwei Spalten zeigen den Index und den letzten Commit (`HEAD`).
- **IDX-2 (MUSS)** Aus dem Vergleich beider Stände werden vorgemerkte Änderungen als added, modified, deleted oder renamed gekennzeichnet. Konfliktdateien werden als conflicted gekennzeichnet, solange der Index mehrere Fassungen enthält.
- **IDX-3 (MUSS)** Die Wirkung von `git add`, `git restore --staged` und `git commit` ist sichtbar: Eine Datei erscheint im Index, verschwindet daraus oder geht in den letzten Commit über.
- **IDX-4 (MUSS)** Standardmäßig werden nur vorgemerkte Dateien und Konflikte angezeigt. Unveränderte Dateien sind einblendbar (SOLL).
- **IDX-5 (MUSS)** Eine Datei gilt nur als umbenannt, wenn ihr Inhalt unverändert ist. Andernfalls erscheint sie als gelöscht und hinzugefügt. Die Anzeige kann deshalb von `git status` abweichen.
- **IDX-6 (MUSS)** Der Bereich weist darauf hin, dass neue und geänderte Dateien erst nach `git add` sichtbar sind. Ist nichts vorgemerkt, lautet der Text „Nothing staged“ und nicht „No changes“.
- **IDX-7 (SOLL)** Bei mehr als 200 Einträgen je Spalte wird nach Ordnern zusammengefasst.

Da das Working Directory nicht gelesen wird, sind folgende Vorgänge nicht oder nur eingeschränkt sichtbar:

| Vorgang | Sichtbarkeit |
|---|---|
| Datei anlegen, ändern oder löschen | Erst nach `git add` oder `git rm` |
| `git restore <datei>` | Nicht sichtbar |
| `git reset --mixed` und `git reset --hard` | Sichtbar, aber nicht voneinander unterscheidbar |
| `git reset --soft` | Unterscheidbar, weil der Index unverändert bleibt |

## 7. Überwachung und Ereignisse

- **CUR-1 (MUSS)** Die Applikation stellt immer nur den aktuellen Zustand des Repositories dar. Frühere Zustände werden nicht gespeichert. Der vorherige Zustand wird nur so lange im Arbeitsspeicher gehalten, wie er für Vergleich und Animation nötig ist.

### 7.1 Überwachung

- **MON-1 (MUSS)** Überwacht wird nur das Git-Verzeichnis, bei Linked Worktrees auch das gemeinsame. Änderungen werden ohne Zutun angezeigt.
- **MON-2 (MUSS)** Dateisystem-Ereignisse sind nur ein Auslöser. Danach wird der Zustand neu aus dem Git-Verzeichnis gelesen und nie aus den Ereignissen abgeleitet. Bereits bekannte Objekte müssen nicht erneut gelesen werden, weil sie unveränderlich sind.
- **MON-3 (MUSS)** Schnell aufeinanderfolgende Ereignisse werden zusammengefasst: Einlesen nach 200 ms Ruhe, spätestens nach 1 s.
- **MON-4 (MUSS)** Vor und nach dem Einlesen werden `HEAD`, Refs und Index verglichen. Haben sie sich geändert, wird erneut eingelesen, damit kein gemischter Zustand entsteht. Temporäre Dateien und Sperrdateien (`*.lock`) werden nicht als Daten gelesen.
- **MON-5 (MUSS)** Schlägt das Einlesen fehl, bleibt der letzte gültige Zustand sichtbar und der Vorgang wird mit wachsendem Abstand wiederholt.
- **MON-6 (MUSS)** Eine regelmäßige Prüfung (Standard: alle 5 s) gleicht verlorene Ereignisse aus. Sie ist auch der Ersatz, wenn die Überwachung nicht verfügbar ist, z. B. auf Netzlaufwerken oder bei erreichtem inotify-Limit unter Linux. Dieser Zustand wird angezeigt.
- **MON-7 (MUSS)** Lesezugriffe der Applikation lösen keine weitere Aktualisierung aus.
- **MON-8 (SOLL)** Manuelles Aktualisieren mit `F5`.

### 7.2 Ereignisse

- **EVT-1 (MUSS)** Aus dem Vergleich des vorherigen mit dem neuen Zustand werden Ereignisse in einfachem Englisch erzeugt und mit Zeitpunkt in der Ereignisliste angezeigt.
- **EVT-2 (MUSS)** Ein Klick auf ein Ereignis hebt die betroffenen Elemente im aktuellen Graphen hervor, soweit sie noch vorhanden sind.
- **EVT-3 (MUSS)** Ist die Ursache nicht eindeutig, beschreibt der Text nur die beobachtete Wirkung. Es werden keine Befehle geraten.
- **EVT-4 (SOLL)** Der Reflog dient als Quelle für die Ursache, z. B. `commit (amend)`, `rebase`, `reset` oder `merge`.
- **EVT-5 (MUSS)** Die Ereignisliste besteht nur aus Text, liegt nur im Arbeitsspeicher und umfasst höchstens die letzten 200 Ereignisse.

Mehrere Git-Befehle in sehr kurzer Folge, z. B. in einem Skript, können zu einer beobachteten Änderung zusammenfallen.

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
| Vormerkung entfernt | `notes.txt was removed from the index.` |
| Konflikt aufgetreten | `main.c has a merge conflict.` |
| Objekte entfernt | `4 unreachable objects were removed from the repository.` |

### 7.3 Animation

- **ANI-1 (MUSS)** Neue Commits erscheinen, Refs gleiten zum neuen Ziel, unerreichbare Commits verblassen. Geänderte Elemente werden kurz hervorgehoben.
- **ANI-2 (MUSS)** Ein Übergang dauert standardmäßig höchstens 800 ms. Trifft währenddessen ein neuer Zustand ein, endet die Animation sofort im aktuellen Zustand.
- **ANI-3 (MUSS)** Animationen sind abschaltbar. Die Systemeinstellung für reduzierte Bewegung wird berücksichtigt, soweit verfügbar.
- **ANI-4 (SOLL)** Bei mehr als 50 gleichzeitig geänderten Elementen wird nur überblendet.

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
- **LRN-8 (MUSS)** Die Erklärung zum Index beschreibt auch das Working Directory und sagt klar, dass die Applikation es nicht anzeigt.
- **LRN-7 (SOLL)** Erklärungen dürfen Git-Befehle nennen, die Applikation führt sie aber nie aus.

Alle Texte funktionieren ohne Internetverbindung.

## 10. Nicht-funktionale Anforderungen

### 10.1 Garantierter Lesezugriff

- **RO-1 (MUSS)** Die Applikation schreibt weder in das Git-Verzeichnis noch in das Working Directory noch in eine Git-Konfiguration. Den Inhalt des Working Directory liest sie auch nicht. Ein Export (UI-8) erfolgt nur auf ausdrückliche Aktion an einen selbst gewählten Ort. Liegt dieser im geöffneten Repository, warnt die Applikation vorher.
- **RO-2 (MUSS)** Die Applikation startet keine Git-Befehle und keine anderen externen Programme, um Repositories zu lesen.
- **RO-3 (MUSS)** Dateien im Git-Verzeichnis werden nur lesend und nur kurz geöffnet. Andere Programme dürfen sie währenddessen schreiben, umbenennen und löschen. Das ist vor allem unter Windows nötig, damit die Applikation Git nicht behindert. Sperrdateien werden nie angelegt.
- **RO-4 (MUSS)** Es finden keine Netzwerkzugriffe statt. Fehlende Objekte werden nicht nachgeladen. Repositories auf Netzlaufwerken sind davon nicht betroffen.
- **RO-5 (MUSS)** Ein automatischer Test vergleicht Inhalte und Änderungszeitpunkte des gesamten Repositories vor und nach der Nutzung aller Funktionen. Es darf keinen Unterschied geben. Ein Export erfolgt im Test an einen Ort außerhalb des Repositories.

### 10.2 Leistung

Referenz: Notebook mit 4 Kernen, 8 GB RAM und SSD, Repository mit 1.000 Commits, 50 Refs und 1.000 Dateien.

| Kennzahl | Zielwert |
|---|---|
| Programmstart bis zur Bedienbarkeit | höchstens 3 s |
| Öffnen bis zur vollständigen Historienansicht | höchstens 2 s |
| Änderung im Repository bis zum Beginn der Anzeige | höchstens 1 s, typisch unter 500 ms |
| Zoomen und Verschieben | mindestens 30 Bilder pro Sekunde |
| Arbeitsspeicher | höchstens 500 MB |

- **PER-1 (MUSS)** Einlesen und Layoutberechnung blockieren die Oberfläche nicht.
- **PER-2 (MUSS)** Bei mehr als 2.000 Commits werden nur die 2.000 neuesten geladen. Ein Hinweis nennt die Einschränkung. Der Wert ist einstellbar.

### 10.3 Plattformen

| Plattform | Mindeststand | Architektur | Paket |
|---|---|---|---|
| Windows | Windows 10 22H2 | x64, Arm64 (SOLL) | ZIP |
| macOS | Älteste von der .NET-Version unterstützte Version | Arm64, x64 | ZIP mit `.app` |
| Linux | Ubuntu 22.04 LTS oder vergleichbar, X11 oder XWayland | x64 | `tar.gz` |

- **PLT-1 (MUSS)** Die Applikation wird je Plattform und Architektur als Archiv bereitgestellt und darf aus mehreren Dateien bestehen. Sie enthält die .NET-Laufzeit.
- **PLT-4 (MUSS)** Die Bereitstellung besteht aus dem Entpacken des Archivs in ein beliebiges Verzeichnis. Installation und Adminrechte sind nicht nötig. Zum Entfernen werden dieses Verzeichnis und das Verzeichnis `.gitvisualizer` im Benutzerverzeichnis gelöscht.
- **PLT-5 (SOLL)** Einstellungen bleiben bei der Aktualisierung auf eine neue Version erhalten.
- **PLT-2 (MUSS)** Die Applikation benötigt kein installiertes Git. Die Startseite weist darauf hin, dass Git für das eigene Arbeiten am Repository nötig ist.

### 10.4 Barrierefreiheit

- **ACC-1 (MUSS)** Keine Information wird nur über Farbe vermittelt. Die Farbpalette ist für verbreitete Farbsehschwächen geeignet.
- **ACC-2 (MUSS)** Textkontrast nach WCAG 2.2 AA.
- **ACC-3 (SOLL)** Elemente im Graphen sind per Tastatur ansteuerbar und haben zugängliche Namen.

### 10.5 Sicherheit und Datenschutz

- **SEC-1 (MUSS)** Keine Telemetrie, keine automatische Suche nach Updates.
- **SEC-2 (MUSS)** Inhalte aus dem Repository werden nur als Text angezeigt und nie als Markup interpretiert oder ausgeführt.
- **SEC-3 (MUSS)** Im Repository konfigurierte Programme wie Hooks, Filter oder fsmonitor werden nie ausgeführt. Aus der Konfiguration werden nur die benötigten Werte gelesen, Verweise auf weitere Konfigurationsdateien werden nicht verfolgt.
- **SEC-4 (MUSS)** Daten im Git-Verzeichnis gelten als nicht vertrauenswürdig. Fehlerhafte Dateien dürfen weder zum Absturz noch zu unbegrenztem Speicherverbrauch führen. Ref-Namen werden geprüft, damit sie nicht auf Dateien außerhalb des Git-Verzeichnisses verweisen können.
- **SEC-5 (MUSS)** Die Applikation schreibt keine Protokolldateien. Fehler werden in der Oberfläche angezeigt und können in die Zwischenablage kopiert werden.

## 11. Technisches Konzept

### 11.1 Architektur

Vorgesehen sind .NET 10 (LTS) und die aktuelle stabile Version von Avalonia.

| Komponente | Aufgabe | Abhängig von |
|---|---|---|
| `GitVisualizer.Core` | Datenmodell, Zustandsvergleich, Ereignisse, Graph-Layout | – |
| `GitVisualizer.Git` | Leser für die Git-Formate, Überwachung | Core |
| `GitVisualizer.App` | Avalonia-Oberfläche, Zeichnen, Animation, Texte | Core, Git |

`Core` kennt weder Git-Formate noch Oberfläche und ist dadurch vollständig automatisiert testbar. Der Git-Zugriff liegt hinter einer Schnittstelle, die nur lesende Operationen enthält. Dadurch bleibt ein Wechsel auf eine Bibliothek möglich, falls sich der eigene Leser als zu aufwendig erweist. Der Graph wird als eigenes Zeichenelement umgesetzt, nicht als ein Steuerelement pro Commit.

```text
Dateisystem -> Überwachung -> Einlesen       -> Zustand -> Vergleich -> Ereignisse
                                                  |
                                                  +-> Layout -> Animation -> Anzeige
```

### 11.2 Datenmodell

| Typ | Wesentliche Inhalte |
|---|---|
| `RepositorySnapshot` | Zeitpunkt, HEAD, Refs, Commits, Index, laufender Vorgang |
| `Commit` | Hash, Eltern, Tree, Autor, Committer, Nachricht, Erreichbarkeit |
| `Ref` | Vollständiger Name, Art, Ziel, Tag-Objekt, Upstream |
| `HeadState` | Branch, detached oder noch nicht existierender Branch |
| `IndexEntry` | Pfad, Hash des Blobs, Dateimodus, Konfliktstufe |
| `FileChange` | Pfad, Änderungsart, alter Pfad |
| `GitObject` | Hash, Typ, Größe, Verweise |
| `RepositoryEvent` | Art, betroffene Elemente, Zeitpunkt, Ursache, Text |

Zustände sind unveränderlich und teilen sich unveränderte Commits und Objekte. Hashes werden mit variabler Länge behandelt, damit SHA-1 und SHA-256 funktionieren.

### 11.3 Gelesene Daten

Die Pfade sind relativ zum Git-Verzeichnis.

| Zweck | Quelle |
|---|---|
| Repository-Format, Upstreams | `config` |
| `HEAD` | `HEAD` |
| Refs | `refs/`, `packed-refs` |
| Commits, Trees, Blobs, Tags | `objects/` (einzelne Objekte und Packfiles) |
| Index und Konflikte | `index` |
| Ursachen, Stash-Einträge, nur dem Reflog bekannte Commits | `logs/` |
| Laufende Vorgänge | `MERGE_HEAD`, `CHERRY_PICK_HEAD`, `REVERT_HEAD`, `rebase-merge/`, `rebase-apply/`, `BISECT_LOG` |
| Linked Worktrees, gemeinsam genutzte Objekte, Shallow Clones | `.git` als Datei, `commondir`, `objects/info/alternates`, `shallow` |

- **FMT-1 (MUSS)** Beim Öffnen werden Formatversion und Erweiterungen des Repositories geprüft. Ist eine davon nicht unterstützt, nennt die Applikation sie in einer verständlichen Meldung und zeigt keine unvollständigen Daten an.
- **FMT-2 (MUSS)** Unterstützt werden SHA-1, einzelne Objekte, Packfiles mit Delta-Kompression, einzelne und gepackte Refs sowie der Index in den Versionen 2 bis 4.
- **FMT-3 (SOLL)** Unterstützt werden auch SHA-256 und das Ref-Format `reftable` (siehe O-12).
- **FMT-4 (MUSS)** Refs werden zuerst einzeln und danach aus `packed-refs` gelesen. Wird ein Objekt nicht gefunden, wird die Liste der Packfiles neu gelesen und die Suche einmal wiederholt. So führen gleichzeitig laufende Aufräumarbeiten von Git nicht zu falschen Ergebnissen.
- **FMT-5 (MUSS)** Reine Beschleunigungsdaten wie `commit-graph` werden nicht benötigt und ignoriert. Ersetzungen unter `refs/replace/` werden nicht angewendet, damit die tatsächlich gespeicherten Verweise sichtbar sind.
- **FMT-6 (MUSS)** Ungültige UTF-8-Zeichen in Pfaden und Nachrichten führen nicht zum Abbruch.

Die Erreichbarkeit berechnet die Applikation selbst aus Refs und `HEAD`. Der Reflog gilt dabei nicht als Ausgangspunkt. Objekte, auf die nur der Index verweist, werden als vorgemerkt und nicht als unerreichbar gekennzeichnet.

### 11.4 Risiken

| Risiko | Maßnahme |
|---|---|
| Zwischenzustände während langer Git-Operationen | MON-3 und MON-4, laufende Vorgänge kennzeichnen |
| Layout springt bei Aktualisierungen | Früher Prototyp mit Rebase- und Merge-Szenarien |
| Eigener Leser interpretiert Daten falsch | Automatischer Vergleich mit den Ergebnissen von Git (Abschnitt 12.1) |
| Neue Git-Versionen verwenden andere Formate, z. B. `reftable` und SHA-256 | Formatprüfung (FMT-1), Aufwand im Prototyp klären |
| Offene Dateien stören `git gc` unter Windows | Dateien nur kurz öffnen (RO-3), Szenario A15 |
| Lernende vermissen Änderungen, die noch nicht vorgemerkt sind | Hinweise nach IDX-6 und LRN-8, Prüfung im Usability-Test |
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

- **Modultests** für den Leser, Zustandsvergleich, Ereignisse und Layout, auch mit beschädigten Daten.
- **Integrationstests** mit Repositories, die per Skript erzeugt werden, auf allen drei Plattformen in der CI. Die Repositories werden mit Git 2.30 und einer aktuellen Version erzeugt.
- **Vergleich mit Git:** Commits, Refs, Index, Objekte und Erreichbarkeit aus dem eigenen Leser müssen mit den Ergebnissen der Git-Kommandozeile übereinstimmen. Git wird nur für die Tests benötigt. Ausgenommen sind Umbenennungen (IDX-5).
- **Test des Lesezugriffs** nach RO-5 bei jedem Build.
- **Usability-Test** mit mindestens fünf Personen ohne Git-Erfahrung vor Version 1.0.

### 12.2 Abnahmeszenarien

Git-Befehle werden im Terminal ausgeführt, während die Applikation geöffnet ist. Die Anzeige eines geöffneten Repositories muss ohne Zutun innerhalb von 1 s folgen.

| Nr. | Aktion | Erwartete Anzeige |
|---|---|---|
| A1 | Ordner ohne Repository öffnen, dann dort `git init` ausführen und ihn erneut öffnen | Zuerst eine Fehlermeldung, danach ein leeres Repository, dessen `HEAD` auf einen noch nicht existierenden Branch zeigt |
| A2 | Datei anlegen, `git add`, `git commit` | Datei erscheint nach `git add` im Index und geht mit dem Commit in die Spalte „Last Commit“ über, erster Commit und Branch erscheinen |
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
| A15 | `git gc` bei geöffneter Applikation | Läuft ohne Fehler durch, die Darstellung bleibt korrekt |
| A16 | Über die Auswahlliste zu einem zweiten Repository wechseln, dort committen | Nur das zweite Repository wird angezeigt und aktualisiert, Änderungen im ersten haben keine Wirkung |
| A17 | Datei ändern, ohne `git add` auszuführen | Keine Änderung der Anzeige, der Hinweis nach IDX-6 ist sichtbar |
| A18 | Applikation auf einem Rechner ohne Git starten und ein Repository öffnen | Vollständige Anzeige |
| A19 | Repository mit unbekannter Formaterweiterung öffnen | Verständliche Meldung, kein Absturz |

### 12.3 Etappen

| Etappe | Inhalt | Ergebnis |
|---|---|---|
| M0 | Prototyp für den eigenen Leser einschließlich Packfiles, Überwachung und stabiles Layout einschließlich aufgeklappter Objekte, Aufwand für `reftable` und SHA-256 geklärt | Größte technische Risiken geklärt |
| M1 | Repository öffnen und wechseln, Historienansicht, Refs, `HEAD`, Details | Statische Anzeige nutzbar |
| M2 | Überwachung, Ereignisse, Animation, unerreichbare Commits | Live-Demo möglich |
| M3 | Index, Remote-Stände | Weg vom Index über den Commit bis zum Remote-Stand sichtbar |
| M4 | Präsentationsmodus, Lernunterstützung, Export | Beide Einsatzszenarien abgedeckt |
| M5 | Objektansicht | Interne Struktur sichtbar |
| M6 | Pakete, Usability-Test, Dokumentation | Version 1.0 |

Alle Etappen einschließlich der Objektansicht gehören zum Umfang von Version 1.0.

## 13. Entscheidungen und offene Punkte

### 13.1 Offen

Bis zu einer Entscheidung gilt die Annahme.

| ID | Frage | Aktuelle Annahme |
|---|---|---|
| O-12 | Werden `reftable` und SHA-256 in Version 1.0 unterstützt? Beide sind für Git 3.0 als Standard für neue Repositories geplant. | Ja (SOLL), endgültige Entscheidung nach dem Prototyp M0. Mindestens wird das Format erkannt und gemeldet. |

### 13.2 Entschieden am 2026-12-13

| ID | Frage | Entscheidung |
|---|---|---|
| O-1 | Open-Source-Lizenz | MIT |
| O-2 | Kostenpflichtige Signierung für macOS und Windows | Nein, stattdessen Anleitung zum ersten Start |
| O-3 | Objektansicht in Version 1.0 | Ja, verpflichtend. Nur die Anzeige ist optional (OBJ-0). |
| O-4 | Standardrichtung des Graphen | Vertikal, neuester Commit oben |
| O-5 | Zwei Repositories nebeneinander | Nein, die Applikation kann aber zweimal gestartet werden |
| O-6 | Zeitreise, Sitzungen speichern und wiedergeben | Entfallen, es wird nur der aktuelle Zustand dargestellt (CUR-1) |
| O-7 | Zeilenweise Diffs | Nicht in Version 1.0 |
| O-8 | Mitgeliefertes Beispiel-Repository | Nein, die Startseite nennt passende Befehle |
| O-9 | Termin oder Vorgaben der Institution | Keine |
| O-10 | Erscheinung der eingeschalteten Objektansicht | Als Ergänzung im Commit-Graphen, beschränkt auf ausgewählte Commits |
| O-11 | Liste zuletzt geöffneter Repositories | Ja, für den einfachen Wechsel (REP-4), gespeichert nach Abschnitt 3.4 |
| O-13 | Git-Zugriff | Eigener Leser statt Git-Kommandozeile |
| O-14 | Anzeige des Working Directory | Entfallen, nur das Git-Verzeichnis wird verarbeitet |
