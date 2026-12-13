# GitVisualizer – Spezifikation

| | |
|---|---|
| Version | 0.13 (Entwurf) |
| Datum | 2026-12-13 |
| Status | Zur Abstimmung, offener Punkt siehe [Abschnitt 13](#13-offene-punkte) |

## 1. Überblick

### 1.1 Ziel

GitVisualizer ist eine Desktop-Applikation für Windows, Linux und macOS, die die Struktur eines lokalen Git-Repositories graphisch darstellt. Sie richtet sich an Personen ohne Git-Erfahrung. Während jemand im Terminal oder in einer IDE mit Git arbeitet, zeigt die Applikation daneben, was sich im Repository verändert.

Die Applikation ist ein reines Anzeigewerkzeug. Sie liest ausschließlich die Daten im Git-Verzeichnis (`.git`), führt keine Git-Befehle aus und verändert das Repository nicht.

### 1.2 Lernziele

Die Darstellung soll folgende Konzepte verständlich machen:

| ID | Konzept |
|---|---|
| L1 | Ein Commit ist ein unveränderlicher Schnappschuss und verweist auf seine Eltern. |
| L2 | Ein Branch ist nur ein beweglicher Zeiger auf einen Commit. |
| L3 | `HEAD` zeigt auf den aktuellen Branch oder direkt auf einen Commit (detached HEAD). |
| L4 | Änderungen gelangen über den Index in einen Commit. |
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
- Anzeige des Working Directory, also neuer oder geänderter Dateien vor `git add`
- Anzeige früherer Zustände des Repositories (Zeitreise) und Aufzeichnung von Sitzungen
- Gleichzeitige Anzeige mehrerer Repositories
- Zeilenweise Darstellung von Änderungen (Diff)
- Analyse sehr großer Repositories
- Übungsaufgaben, Quiz, Lernfortschritt oder ein mitgeliefertes Beispiel-Repository

### 1.5 Prioritäten

**MUSS:** für Version 1.0 zwingend. **SOLL:** für Version 1.0 vorgesehen, Verschiebung nur mit Begründung. **KANN:** Erweiterung für später.

## 2. Begriffe

| Begriff | Bedeutung in diesem Dokument |
|---|---|
| Git-Verzeichnis | Verzeichnis mit den Daten des Repositories, normalerweise `.git`, bei Bare Repositories das Repository selbst |
| Ref | Benannter Zeiger: lokaler Branch, Remote-Tracking-Branch, Tag, Stash-Eintrag oder sonstige Ref, z. B. für Notizen (`refs/notes/`) |
| Erreichbar | Objekt, das von einer Ref oder von `HEAD` aus über gespeicherte Verweise gefunden wird. `HEAD` anderer Worktrees zählt dabei mit. |
| Vorgemerkt (staged) | Inhalt im Index, der vom letzten Commit abweicht. Blobs, auf die nur der Index verweist, gelten als vorgemerkt und nicht als unerreichbar. |
| Unerreichbar | Vorhandenes Objekt, das weder erreichbar noch vorgemerkt ist, auch wenn der Reflog es noch kennt |
| Zustand | Abbild aller dargestellten Repository-Daten zu einem Zeitpunkt |
| Ereignis | Aus zwei aufeinanderfolgenden Zuständen abgeleitete Änderung |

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

- **UI-1 (MUSS)** Das Hauptfenster enthält die Graph-Ansicht, den Detailbereich, den Bereich „Index / Last Commit“ und die Ereignisliste. Alle Bereiche außer der Graph-Ansicht sind ausblendbar und in der Größe veränderbar.
- **UI-2 (MUSS)** Es gibt genau eine Graph-Ansicht. Standardmäßig zeigt sie die Historie (Abschnitt 5), die Objektansicht (Abschnitt 8) ergänzt sie bei Bedarf.
- **UI-3 (MUSS)** Die Applikation enthält keine Bedienelemente, die wie Git-Aktionen wirken. Elemente im Graphen können nicht mit der Maus verschoben werden.
- **UI-4 (MUSS)** Alle Texte der Oberfläche sind Englisch, einschließlich Meldungen, Ereignissen und Erklärungen. Fachbegriffe entsprechen der offiziellen Git-Dokumentation.
- **UI-5 (SOLL)** Helles und dunkles Farbschema, standardmäßig nach Systemeinstellung.
- **UI-6 (SOLL)** Export der aktuellen Graph-Ansicht als PNG oder SVG an einen selbst gewählten Ort.

### 3.2 Navigation

- **NAV-1 (MUSS)** Zoomen, Verschieben, „Fit to window“ und „Go to HEAD“.
- **NAV-2 (MUSS)** Ein Klick wählt ein Element aus und zeigt Details. Vorfahren des ausgewählten Commits werden hervorgehoben.
- **NAV-3 (SOLL)** Hashes und Ref-Namen können in die Zwischenablage kopiert werden.
- **NAV-4 (KANN)** Suche nach Hash-Präfix, Commit-Nachricht, Autor und Ref-Name.

### 3.3 Präsentationsmodus

- **PRE-1 (MUSS)** Ein Tastendruck schaltet den Präsentationsmodus um: größere Schrift und Knoten, stärkere Linien, nur Graph-Ansicht und letztes Ereignis.
- **PRE-2 (MUSS)** Die Skalierung der Oberfläche ist unabhängig vom Zoom des Graphen einstellbar (100 % bis 250 %).
- **PRE-3 (SOLL)** Das Fenster kann im Vordergrund gehalten werden, sofern die Plattform das zulässt.
- **PRE-4 (SOLL)** Die Darstellung bleibt bei 640 px Fensterbreite benutzbar, damit ein Terminal daneben Platz hat.

### 3.4 Einstellungen

- **SET-1 (SOLL)** Fenstergröße, Bereichsaufteilung, Anzeigeoptionen und die Liste zuletzt geöffneter Repositories werden automatisch gespeichert und gelten für alle Repositories.
- **SET-2 (SOLL)** Speicherort ist ausschließlich das Unterverzeichnis `.gitvisualizer` des Benutzerverzeichnisses, also `%USERPROFILE%\.gitvisualizer` (Windows) oder `~/.gitvisualizer` (Linux, macOS). Die Einstellungen stehen in `settings.json`, weitere Dateien sind bei Bedarf möglich.
- **SET-3 (SOLL)** Fehlende oder ungültige Werte werden durch Standardwerte ersetzt. Ist das Speichern nicht möglich, weist die Applikation einmal darauf hin und bleibt voll nutzbar.

## 4. Repository öffnen

- **REP-1 (MUSS)** Der Pfad kann eingegeben, über einen Ordnerdialog gewählt oder per Drag-and-drop übergeben werden. Liegt er in einem Unterordner eines Repositories, wird dessen Wurzel verwendet.
- **REP-2 (MUSS)** Nur bestehende Git-Repositories können geöffnet werden. Andernfalls erscheint eine verständliche Fehlermeldung, und ein bereits geöffnetes Repository bleibt angezeigt.
- **REP-3 (MUSS)** Es ist immer genau ein Repository geöffnet. Der Wechsel erfolgt ohne Neustart mit höchstens zwei Klicks über eine Liste der zuletzt geöffneten Repositories in der Kopfzeile.
- **REP-4 (MUSS)** Beim Wechsel werden Auswahl und Ereignisliste geleert. Anzeigeoptionen bleiben erhalten, ausgenommen die Objektansicht (OBJ-1).
- **REP-5 (SOLL)** Die Liste umfasst höchstens 20 Einträge. Nicht mehr vorhandene Repositories sind gekennzeichnet, Einträge können entfernt werden.
- **REP-6 (SOLL)** Der Pfad kann als Kommandozeilenargument übergeben werden.

### 4.1 Sonderfälle

| Fall | Erwartetes Verhalten | Priorität |
|---|---|---|
| Leeres Repository ohne Commit | `HEAD` zeigt auf einen noch nicht existierenden Branch, Hinweis „No commits yet“ | MUSS |
| Laufender Merge, Rebase, Cherry-pick, Revert oder Bisect | Der Vorgang wird angezeigt | MUSS |
| Mehrere Wurzel-Commits, Merges mit mehr als zwei Eltern | Korrekte Darstellung | MUSS |
| Keine Leseberechtigung für das Git-Verzeichnis | Meldung mit Erklärung der Ursache | MUSS |
| Beschädigte Daten oder fehlende Objekte, auch bei Partial Clones | Lesbare Teile werden angezeigt, fehlende Objekte gekennzeichnet | MUSS |
| Geöffnetes Repository wird gelöscht oder verschoben | Letzter Zustand bleibt sichtbar, mit deutlicher Meldung. Unter Windows lässt sich der Ordner nicht umbenennen oder verschieben, solange das Repository geöffnet ist. | MUSS |
| Shallow Clone | Die abgeschnittene Historie ist als solche gekennzeichnet | SOLL |
| Bare Repository | Der Bereich „Index / Last Commit“ entfällt | SOLL |
| Mehrere Worktrees (`git worktree`) | Das gemeinsame Git-Verzeichnis wird mitgelesen und mitüberwacht. `HEAD` anderer Worktrees ist als solcher gekennzeichnet. | SOLL |
| Klon mit gemeinsam genutzten Objekten (`alternates`) | Objekte werden auch aus dem verwiesenen Verzeichnis gelesen | SOLL |
| Submodule | Anzeige als Verweis auf einen externen Commit, kein Abstieg in das Submodul | SOLL |

## 5. Historienansicht

### 5.1 Commits

- **HIS-1 (MUSS)** Jeder Commit ist ein Knoten mit Kurz-Hash und erster Zeile der Nachricht.
- **HIS-2 (MUSS)** Kanten sind Pfeile **vom Kind zum Elternteil**, wie in der Datenstruktur von Git. Bei Merge-Commits ist der erste Elternteil unterscheidbar.
- **HIS-3 (MUSS)** Der Graph verläuft vertikal mit dem neuesten Commit oben. Die Reihenfolge ist topologisch, Zeitstempel entscheiden nur zwischen gleichwertigen Positionen.
- **HIS-4 (SOLL)** Umschaltbar auf horizontal mit dem neuesten Commit rechts.
- **HIS-5 (MUSS)** Das Layout ist deterministisch und stabil: Bei einer Aktualisierung behalten bestehende Commits immer ihre Spur. Ein Branch wie `main` kann dadurch in eine andere als die linke Spur geraten. Erst beim erneuten Öffnen wird neu angeordnet.
- **HIS-6 (SOLL)** Lange lineare Abschnitte ohne Refs können zusammengeklappt werden.
- **HIS-7 (MUSS)** Bei mehr als 2.000 Commits werden nur die 2.000 neuesten dargestellt, mit einem Hinweis. Die Einschränkung betrifft nur die Darstellung, nicht die Berechnung der Erreichbarkeit.

### 5.2 Refs und HEAD

- **REF-1 (MUSS)** Refs und `HEAD` sind Beschriftungen mit Pfeil auf ihr Ziel. Ihre Art ist durch Form oder Symbol unterscheidbar. Mehrere Refs auf demselben Commit sind alle erkennbar.
- **REF-2 (MUSS)** `HEAD` zeigt auf die Branch-Beschriftung, im Zustand „detached“ direkt auf den Commit.
- **REF-3 (MUSS)** Branch-Farben sind nur eine Lesehilfe. Der Erklärtext stellt klar, dass Commits in Git keinem Branch gehören.
- **REF-4 (MUSS)** Für Branches mit Upstream wird angezeigt, wie viele Commits sie voraus oder zurück sind, mit dem Hinweis, dass es sich um den zuletzt bekannten Stand des Remotes handelt.
- **REF-5 (SOLL)** Lightweight und annotated Tags sind unterscheidbar.
- **REF-6 (SOLL)** Arten von Refs sind einzeln ausblendbar.
- **REF-7 (SOLL)** Jeder Stash-Eintrag wird als eigene Knotenart mit einem einzigen Knoten dargestellt.

### 5.3 Unerreichbare Commits

- **UNR-1 (MUSS)** Alle unerreichbaren Commits, die im Objektspeicher noch vorhanden sind, werden standardmäßig blass und gestrichelt angezeigt, auch nach dem erneuten Öffnen und unabhängig vom Reflog. Sie verschwinden erst, wenn Git sie entfernt.
- **UNR-2 (SOLL)** Unerreichbare Commits sind ausblendbar.
- **UNR-3 (SOLL)** Der Detailbereich zeigt, ob der Reflog den Commit noch kennt und durch welchen Vorgang er unerreichbar wurde, sofern der Reflog das hergibt.

### 5.4 Detailbereich

- **DET-1 (MUSS)** Für Commits: vollständiger Hash, Nachricht, Autor, Committer, Zeitpunkte, Eltern, Refs und Liste der geänderten Dateien mit Art der Änderung im Vergleich zum ersten Elternteil.
- **DET-2 (MUSS)** Für Refs: vollständiger Name, Art, Ziel und gegebenenfalls Upstream.
- **DET-3 (MUSS)** Angezeigte Commits und Refs sind anklickbar.
- **DET-4 (SOLL)** E-Mail-Adressen sind standardmäßig verborgen, damit sie bei Vorführungen nicht sichtbar sind.

## 6. Index und letzter Commit

- **IDX-1 (MUSS)** Die Spalte „Index“ zeigt vorgemerkte Änderungen als added, modified, deleted oder renamed sowie Konfliktdateien als conflicted. Die Spalte „Last Commit“ zeigt die Dateien des Commits, auf den `HEAD` zeigt.
- **IDX-2 (MUSS)** Die Wirkung von `git add`, `git restore --staged` und `git commit` ist sichtbar: Eine Änderung wird vorgemerkt, ist nicht mehr vorgemerkt oder geht in den letzten Commit über.
- **IDX-3 (MUSS)** Eine Datei gilt nur als umbenannt, wenn ihr Inhalt unverändert ist. Andernfalls erscheint sie als gelöscht und hinzugefügt. Das gilt auch für DET-1 und kann von der Ausgabe von Git abweichen.
- **IDX-4 (MUSS)** Der Bereich weist darauf hin, dass neue und geänderte Dateien erst nach `git add` sichtbar sind. Ist nichts vorgemerkt, lautet der Text „Nothing staged“ und nicht „No changes“.
- **IDX-5 (SOLL)** Unveränderte Dateien sind in der Spalte „Index“ einblendbar. Bei mehr als 200 Einträgen je Spalte wird nach Ordnern zusammengefasst.

Nicht sichtbar sind Vorgänge, die nur das Working Directory betreffen, z. B. das Bearbeiten einer Datei oder `git restore <datei>`. `git reset --mixed` und `git reset --hard` sind nicht voneinander unterscheidbar.

## 7. Überwachung und Ereignisse

### 7.1 Überwachung

- **MON-1 (MUSS)** Das Git-Verzeichnis wird überwacht und Änderungen werden ohne Zutun angezeigt. Dargestellt wird immer nur der aktuelle Zustand. Der vorherige wird nur für Vergleich und Animation im Arbeitsspeicher gehalten.
- **MON-2 (MUSS)** Dateisystem-Ereignisse sind nur ein Auslöser. Der Zustand wird danach neu gelesen und nie aus den Ereignissen abgeleitet. Bereits bekannte Objekte müssen nicht erneut gelesen werden, weil sie unveränderlich sind.
- **MON-3 (MUSS)** Schnell aufeinanderfolgende Ereignisse werden zusammengefasst: Einlesen nach 200 ms Ruhe, spätestens nach 500 ms.
- **MON-4 (MUSS)** Haben sich `HEAD`, Refs oder Index während des Einlesens geändert, wird erneut eingelesen, damit kein gemischter Zustand entsteht.
- **MON-5 (MUSS)** Schlägt das Einlesen fehl, bleibt der letzte gültige Zustand sichtbar und der Vorgang wird mit wachsendem Abstand wiederholt.
- **MON-6 (MUSS)** Eine Prüfung alle 5 s gleicht verlorene Ereignisse aus. Sie ist auch der Ersatz, wenn Dateisystem-Ereignisse nicht verfügbar sind, z. B. auf Netzlaufwerken. Das wird angezeigt.
- **MON-7 (SOLL)** Manuelles Aktualisieren mit `F5`.

### 7.2 Ereignisse

- **EVT-1 (MUSS)** Aus dem Vergleich zweier Zustände werden Ereignisse in einfachem Englisch erzeugt und mit Zeitpunkt angezeigt. Die Liste liegt nur im Arbeitsspeicher und umfasst höchstens 200 Einträge.
- **EVT-2 (MUSS)** Ein Klick auf ein Ereignis hebt die betroffenen Elemente im Graphen hervor, soweit sie noch vorhanden sind.
- **EVT-3 (MUSS)** Der Text beschreibt die beobachtete Wirkung. Eine Ursache wird nur genannt, wenn sie eindeutig ist. Befehle werden nicht geraten.
- **EVT-4 (SOLL)** Der Reflog dient als Quelle für die Ursache, z. B. `commit (amend)`, `rebase`, `reset` oder `merge`.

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
| Änderung vorgemerkt | `notes.txt was staged.` |
| Vormerkung entfernt | `notes.txt is no longer staged.` |
| Konflikt aufgetreten | `main.c has a merge conflict.` |
| Objekte entfernt | `4 unreachable objects were removed from the repository.` |

### 7.3 Animation

- **ANI-1 (MUSS)** Neue Commits erscheinen, Refs gleiten zum neuen Ziel, unerreichbare Commits verblassen. Geänderte Elemente werden kurz hervorgehoben.
- **ANI-2 (MUSS)** Ein Übergang dauert standardmäßig höchstens 800 ms. Trifft währenddessen ein neuer Zustand ein, endet die Animation sofort im aktuellen Zustand.
- **ANI-3 (MUSS)** Animationen sind abschaltbar. Die Systemeinstellung für reduzierte Bewegung wird berücksichtigt, soweit verfügbar.
- **ANI-4 (SOLL)** Die Geschwindigkeit ist einstellbar. Bei mehr als 50 gleichzeitig geänderten Elementen wird nur überblendet.

## 8. Objektansicht

Die Objektansicht ergänzt den Commit-Graphen um die übrigen Teile des internen gerichteten azyklischen Graphen von Git. So wird sichtbar, dass Historie und Objekte ein gemeinsamer Graph sind.

```text
   o  d4e5f6  Add login ---> [tree 66f0a1] --main.c----> (blob 7898ab)
   |                                       \-src-------> [tree 0858cd] --> ...
   |
   o  9bc0de  Initial commit
```

- **OBJ-1 (MUSS)** Die Objektansicht ist nach dem Öffnen eines Repositories ausgeschaltet, weil der Objektgraph schnell unübersichtlich wird. Sie kann jederzeit mit einem Klick oder Tastendruck umgeschaltet werden. Auswahl, Zoom und Bildausschnitt bleiben dabei erhalten.
- **OBJ-2 (MUSS)** Tree, Blob und annotated Tag sind eigene Knotenarten mit unterschiedlicher Form und Kurz-Hash. Jedes Objekt erscheint genau einmal, mehrfach verwendete Objekte haben mehrere eingehende Kanten.
- **OBJ-3 (MUSS)** Kanten entsprechen den gespeicherten Verweisen. Datei- und Ordnernamen stehen an der **Kante**, weil sie im Tree und nicht im Blob gespeichert sind.
- **OBJ-4 (MUSS)** Standardmäßig erscheinen Objekte nur für den ausgewählten Commit: zunächst sein Wurzel-Tree mit den direkten Einträgen, weitere Trees werden einzeln auf- und zugeklappt.
- **OBJ-5 (MUSS)** Trees und Blobs stehen seitlich neben dem Commit-Graphen, bei horizontaler Richtung darunter. Commits behalten ihre Spur und Reihenfolge, nur ihre Abstände dürfen wachsen.
- **OBJ-6 (MUSS)** Der Index ist als eigener Knoten mit Verweisen auf Blobs einblendbar. Damit wird erkennbar, dass `git add` bereits ein Blob erzeugt.
- **OBJ-7 (MUSS)** Unerreichbare Objekte, die zu keinem Commit gehören, etwa Blobs aus überschriebenen Vormerkungen, sind in einem eigenen, beschrifteten Bereich am Rand einblendbar.
- **OBJ-8 (MUSS)** Der Detailbereich zeigt Typ, Größe, vollständigen Hash und lesbaren Inhalt. Textinhalte werden bis 100 KB angezeigt, Binärinhalte nur mit ihrer Größe.
- **OBJ-9 (SOLL)** Commits können angeheftet werden, damit die Objekte mehrerer Commits gleichzeitig sichtbar bleiben. Bei zwei angehefteten Commits werden gemeinsame und neue Objekte unterschiedlich hervorgehoben.
- **OBJ-10 (SOLL)** Bei insgesamt bis zu 300 Objekten können die Objekte aller Commits auf einmal aufgeklappt werden.

Packfiles und Delta-Kompression betreffen nur die Speicherung und werden nicht dargestellt.

## 9. Lernunterstützung

- **LRN-1 (MUSS)** Zu jedem ausgewählten Element gibt es im Detailbereich einen kurzen Abschnitt „What is this?“, der sich auf das konkrete Element bezieht.
- **LRN-2 (MUSS)** Die Erklärung zum Index beschreibt auch das Working Directory und sagt klar, dass die Applikation es nicht anzeigt.
- **LRN-3 (MUSS)** Eine Legende erklärt alle Formen, Linien und Farben.
- **LRN-4 (MUSS)** Ohne geöffnetes Repository zeigt eine Startseite, wie man eines öffnet und mit welchen Git-Befehlen man ein erstes Übungs-Repository anlegt. Sie weist darauf hin, dass dafür Git installiert sein muss.
- **LRN-5 (SOLL)** Ein Glossar erklärt die Git-Begriffe. Begriffe in Erklärtexten verweisen darauf.
- **LRN-6 (SOLL)** Zu jeder Ereignisart gibt es eine ausführlichere Erklärung.
- **LRN-7 (SOLL)** Die Abschnitte „What is this?“ sind ausblendbar.

Alle Texte funktionieren ohne Internetverbindung.

## 10. Nicht-funktionale Anforderungen

### 10.1 Lesezugriff, Sicherheit und Datenschutz

- **SEC-1 (MUSS)** Die Applikation schreibt weder in das Git-Verzeichnis noch in das Working Directory noch in eine Git-Konfiguration. Ein Export (UI-6) in das geöffnete Repository wird abgelehnt.
- **SEC-2 (MUSS)** Sie startet weder Git noch im Repository konfigurierte Programme wie Hooks oder Filter.
- **SEC-3 (MUSS)** Dateien im Git-Verzeichnis werden nur kurz und ohne Sperre geöffnet, sodass Git sie jederzeit ersetzen oder löschen kann.
- **SEC-4 (MUSS)** Es gibt keine Verbindungen zu Remotes oder Online-Diensten, also auch keine Telemetrie und keine Suche nach Updates.
- **SEC-5 (MUSS)** Daten im Repository gelten als nicht vertrauenswürdig. Sie werden nur als Text angezeigt. Fehlerhafte Dateien und ungültige Zeichen führen weder zum Absturz noch zu unbegrenztem Speicherverbrauch. Ref-Namen können nicht auf Dateien außerhalb des Git-Verzeichnisses verweisen.
- **SEC-6 (MUSS)** Die Applikation schreibt keine Protokolldateien. Fehlermeldungen können in die Zwischenablage kopiert werden.

### 10.2 Leistung

Referenz: Notebook mit 4 Kernen, 8 GB RAM und SSD, Repository mit 1.000 Commits, 50 Refs und 1.000 Dateien auf einem lokalen Laufwerk.

| Kennzahl | Zielwert |
|---|---|
| Programmstart bis zur Bedienbarkeit | höchstens 3 s |
| Öffnen bis zur Anzeige aller erreichbaren Commits | höchstens 2 s |
| Änderung im Repository bis zum Beginn der Anzeige | höchstens 1 s |
| Zoomen und Verschieben | mindestens 30 Bilder pro Sekunde |
| Arbeitsspeicher | höchstens 500 MB |

- **PER-1 (MUSS)** Einlesen und Layoutberechnung blockieren die Oberfläche nicht.
- **PER-2 (MUSS)** Beim Öffnen werden zuerst die erreichbaren Commits angezeigt und danach die unerreichbaren nachgeladen. Das Nachladen wird angezeigt und erzeugt keine Ereignisse. Grund: Bei vielen einzelnen Objekten kann das erste Lesen unter Windows mehrere Sekunden dauern, weil der Virenscanner jede Datei prüft.

### 10.3 Plattformen und Bereitstellung

| Plattform | Mindeststand | Architektur | Archiv |
|---|---|---|---|
| Windows | Windows 10 22H2 | x64, Arm64 (SOLL) | ZIP |
| macOS | Älteste von der .NET-Version unterstützte Version | Arm64, x64 | ZIP mit `.app` |
| Linux | Ubuntu 22.04 LTS oder vergleichbar, X11 oder XWayland | x64 | `tar.gz` |

- **PLT-1 (MUSS)** Die Applikation wird als Archiv über GitHub Releases bereitgestellt. Entpacken in ein beliebiges Verzeichnis genügt, Installation und Adminrechte sind nicht nötig.
- **PLT-2 (MUSS)** Das Archiv enthält die .NET-Laufzeit. Weder .NET noch Git müssen installiert sein.
- **PLT-3 (MUSS)** Die Pakete werden nicht kostenpflichtig signiert. Eine Anleitung erklärt, wie man sie trotz der Warnungen von Windows und macOS startet.
- **PLT-4 (MUSS)** Der Quellcode steht unter der MIT-Lizenz.

### 10.4 Barrierefreiheit

- **ACC-1 (MUSS)** Keine Information wird nur über Farbe vermittelt. Die Farbpalette ist für verbreitete Farbsehschwächen geeignet.
- **ACC-2 (MUSS)** Textkontrast nach WCAG 2.2 AA.
- **ACC-3 (SOLL)** Alle Funktionen und Elemente im Graphen sind per Tastatur erreichbar und haben zugängliche Namen.

## 11. Technisches Konzept

### 11.1 Architektur

Die Applikation wird in C# mit .NET 10 (LTS) und der aktuellen stabilen Version von Avalonia entwickelt. Quellcode einschließlich aller Bezeichner und Kommentare ist auf Englisch verfasst, die Spezifikation auf Deutsch.

| Komponente | Aufgabe | Abhängig von |
|---|---|---|
| `GitVisualizer.Core` | Datenmodell, Zustandsvergleich, Ereignisse, Graph-Layout | – |
| `GitVisualizer.Git` | Eigener Leser für die Git-Formate, Überwachung | Core |
| `GitVisualizer.App` | Avalonia-Oberfläche, Zeichnen, Animation, Texte | Core, Git |

```text
Dateisystem -> Überwachung -> Einlesen -> Zustand -> Vergleich -> Ereignisse
                                             |
                                             +-> Layout -> Animation -> Anzeige
```

- `Core` kennt weder Git-Formate noch Oberfläche und ist dadurch vollständig automatisiert testbar.
- Der Leser liegt hinter einer Schnittstelle. Dadurch bleibt ein Wechsel auf eine Bibliothek möglich, falls er sich als zu aufwendig erweist.
- Zustände sind unveränderlich und teilen sich unveränderte Commits und Objekte.
- Der Graph wird als eigenes Zeichenelement umgesetzt, nicht als ein Steuerelement pro Commit.

### 11.2 Gelesene Daten

Die Pfade sind relativ zum Git-Verzeichnis.

| Zweck | Quelle |
|---|---|
| Repository-Format, Upstreams | `config` |
| `HEAD` und Refs | `HEAD`, `refs/`, `packed-refs`, `reftable/` |
| Commits, Trees, Blobs, Tags | `objects/` (einzelne Objekte und Packfiles) |
| Index und Konflikte | `index` |
| Reflog, Stash-Einträge | `logs/`, `reftable/` |
| Laufende Vorgänge | `MERGE_HEAD`, `CHERRY_PICK_HEAD`, `REVERT_HEAD`, `rebase-merge/`, `rebase-apply/`, `BISECT_LOG` |
| Worktrees, gemeinsam genutzte Objekte, Shallow Clones | `.git` als Datei, `commondir`, `worktrees/`, `objects/info/alternates`, `shallow` |

- **FMT-1 (MUSS)** Unterstützt werden SHA-1, einzelne Objekte, Packfiles mit Delta-Kompression, einzelne und gepackte Refs sowie der Index in den Versionen 2 bis 4.
- **FMT-2 (MUSS)** Unterstützt werden auch SHA-256 und das Ref-Format `reftable`. Beide sind für Git 3.0 als Standard für neue Repositories geplant.
- **FMT-3 (MUSS)** Verwendet ein Repository ein nicht unterstütztes Format, wird es nicht geöffnet. Die Meldung nennt das Format. Ausgenommen ist FMT-6.
- **FMT-4 (MUSS)** Gleichzeitig laufende Aufräumarbeiten von Git führen nicht zu falschen Ergebnissen. Refs werden zuerst einzeln und danach aus `packed-refs` gelesen. Wird ein Objekt nicht gefunden, wird die Liste der Packfiles neu gelesen und die Suche einmal wiederholt.
- **FMT-5 (MUSS)** Beschleunigungsdaten wie `commit-graph`, Sperrdateien (`*.lock`) und Ersetzungen unter `refs/replace/` werden ignoriert. Verweise in `config` auf weitere Konfigurationsdateien werden nicht verfolgt.
- **FMT-6 (MUSS)** Ein geteilter Index (Split Index) wird nicht unterstützt. Das Repository wird trotzdem geöffnet, anstelle des Index erscheint ein Hinweis.

### 11.3 Risiken

| Risiko | Maßnahme |
|---|---|
| Eigener Leser interpretiert Daten falsch | Automatischer Vergleich mit Git (Abschnitt 12.1) |
| Neue Git-Versionen verwenden andere Formate | Formatprüfung (FMT-3), Vergleich mit einer aktuellen Git-Version (Abschnitt 12.1) |
| Layout springt bei Aktualisierungen oder durch aufgeklappte Objekte | Früher Prototyp mit Merge, Rebase und Objektansicht |
| Lernende vermissen Änderungen, die noch nicht vorgemerkt sind | Hinweise (IDX-4, LRN-2), Prüfung im Usability-Test |

## 12. Qualitätssicherung und Umsetzung

### 12.1 Tests

- **Modultests** für Leser, Zustandsvergleich, Ereignisse und Layout, auch mit beschädigten Daten.
- **Vergleich mit Git:** Per Skript werden Repositories mit Git 2.30 und einer aktuellen Version erzeugt. Die Ergebnisse des Lesers müssen mit denen der Git-Kommandozeile übereinstimmen, ausgenommen Umbenennungen (IDX-3). Die Tests laufen auf allen drei Plattformen in der CI. Nur dafür wird Git benötigt.
- **Test des Lesezugriffs:** Inhalte und Änderungszeitpunkte des gesamten Repositories sind vor und nach der Nutzung aller Funktionen identisch.
- **Usability-Test** mit mindestens fünf Personen ohne Git-Erfahrung vor Version 1.0.

### 12.2 Abnahmeszenarien

Git-Befehle werden im Terminal ausgeführt, während die Applikation geöffnet ist. Die Anzeige eines geöffneten Repositories folgt ohne Zutun innerhalb der Zeit nach Abschnitt 10.2.

| Nr. | Aktion | Erwartete Anzeige |
|---|---|---|
| A1 | Ordner ohne Repository öffnen, dann dort `git init` ausführen und ihn erneut öffnen | Zuerst eine Fehlermeldung, danach ein leeres Repository, dessen `HEAD` auf einen noch nicht existierenden Branch zeigt |
| A2 | Datei anlegen, `git add`, `git commit` | Nach dem Anlegen keine Änderung, nur der Hinweis nach IDX-4. Nach `git add` erscheint die Datei in der Spalte „Index“, nach dem Commit in „Last Commit“. Erster Commit und Branch erscheinen. |
| A3 | `git switch -c feature`, zwei Commits | Nur `feature` und `HEAD` bewegen sich, `main` bleibt stehen |
| A4 | Fast-Forward-Merge | `main` bewegt sich, kein neuer Commit |
| A5 | Merge mit divergierten Branches | Neuer Commit mit zwei Eltern, erster Elternteil erkennbar |
| A6 | Merge mit Konflikt | Laufender Merge und Konfliktdateien sichtbar, danach aufgelöst |
| A7 | `git commit --amend` | Neuer Commit, alter Commit wird als unerreichbar dargestellt |
| A8 | `git rebase main` | Neue Commits mit neuen Hashes, alte Commits bleiben blass sichtbar |
| A9 | `git reset --hard HEAD~2`, danach das Repository erneut öffnen | Branch springt zurück, zwei Commits werden unerreichbar und sind auch nach dem erneuten Öffnen sichtbar |
| A10 | `git switch --detach <hash>` | `HEAD` zeigt direkt auf den Commit, Erklärung verfügbar |
| A11 | `git fetch` | `origin/main` bewegt sich, `main` nicht, Rückstand wird angezeigt |
| A12 | Datei vormerken, ändern, erneut vormerken | Objektansicht mit eingeblendetem Index und unerreichbaren Objekten zeigt zwei Blobs: auf den neuen verweist der Index, der alte ist unerreichbar |
| A13 | Zwei Dateien mit gleichem Inhalt committen | Objektansicht zeigt ein Blob mit zwei eingehenden, unterschiedlich benannten Kanten |
| A14 | `git gc`, danach `git reflog expire --expire=now --all` und `git gc --prune=now` | Läuft ohne Fehler durch. Nach dem ersten Befehl bleibt die Darstellung gleich, am Ende sind die unerreichbaren Commits verschwunden. |
| A15 | Über die Liste zu einem zweiten Repository wechseln, dort committen | Nur das zweite Repository wird angezeigt und aktualisiert, Änderungen im ersten haben keine Wirkung |
| A16 | Repository auf einem Rechner ohne Git öffnen | Vollständige Anzeige |
| A17 | Repository mit unbekannter Formaterweiterung öffnen | Meldung nach FMT-3 |

### 12.3 Etappen

| Etappe | Inhalt | Ergebnis |
|---|---|---|
| M0 | Prototyp für Leser, Überwachung und Layout mit aufgeklappten Objekten | Größte technische Risiken geklärt (abgeschlossen) |
| M1 | Repository öffnen und wechseln, Historienansicht, Refs, Detailbereich | Statische Anzeige nutzbar |
| M2 | Überwachung, Ereignisse, Animation, unerreichbare Commits | Live-Demo möglich |
| M3 | Index und letzter Commit | Weg vom Index in den Commit sichtbar |
| M4 | Präsentationsmodus, Lernunterstützung, Einstellungen, Export | Beide Einsatzszenarien abgedeckt |
| M5 | Objektansicht | Interne Struktur sichtbar |
| M6 | Pakete, Usability-Test, Dokumentation | Version 1.0 |

## 13. Offene Punkte

| ID | Frage | Annahme bis zur Entscheidung |
|---|---|---|
| O-2 | Wie wird ein Index mit vielen Dateien in der Objektansicht dargestellt (OBJ-6)? Im Prototyp schiebt er den ausgewählten Commit weit nach unten. | Vorgemerkte Änderungen werden einzeln gezeigt, unveränderte Dateien zusammengefasst. Entscheidung vor M5. |
