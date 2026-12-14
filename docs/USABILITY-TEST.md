# Usability-Test

Grundlage ist Abschnitt 12.1 der [Spezifikation](../SPECIFICATION.md): Vor Version 1.0 testen mindestens fünf Personen ohne Git-Erfahrung die Applikation. Geprüft wird die Applikation, nicht die Person.

## Was der Test beantworten soll

1. Verstehen die Teilnehmenden anhand der Anzeige, was ein Git-Befehl bewirkt (Lernziele L1 bis L8)?
2. Bemerken sie, dass Änderungen erst nach `git add` erscheinen, oder halten sie die Applikation für fehlerhaft (Risiko in Abschnitt 11.3)?
3. Finden sie Erklärungen ohne Hilfe?
4. Lässt sich das Paket trotz der Warnung des Betriebssystems starten (PLT-3)?

## Vorbereitung

- Pro Person etwa 60 Minuten und ein eigener Rechner mit Git, einem Texteditor und einem Terminal. Das Archiv liegt als Download bereit, damit die Warnung des Betriebssystems erscheint.
- Name und E-Mail-Adresse sind in Git eingetragen, der Standard-Branch heißt `main`.
- Auf dem Rechner gibt es keinen Ordner `.gitvisualizer` im Benutzerverzeichnis.
- Möglichst verschiedene Systeme verwenden, mindestens einmal Windows und einmal macOS.
- Den Ablauf vorher einmal selbst durchspielen.

**Auswahl:** Personen, die mit Dateien und Ordnern umgehen können, aber Git noch nie oder nur nach Anleitung verwendet haben.

**Datenschutz:** Notizen nur mit Kürzel (P1, P2, …) führen. Ton oder Bildschirm nur mit Einverständnis aufnehmen und nach der Auswertung löschen.

## Einleitung für die Teilnehmenden

> Git speichert Versionen von Dateien. Sie bekommen die Befehle von mir und müssen nichts auswendig wissen. Sagen Sie bitte laut, was Sie sehen und was Sie erwarten. Wir testen das Programm, nicht Sie. Sie können jederzeit aufhören.

Nicht helfen und nichts erklären. Auf Fragen antworten: „Was würden Sie vermuten?“ Nach etwa zwei Minuten ohne Fortschritt einen Hinweis geben und das notieren.

## Aufgaben

Die Teilnehmenden geben die Befehle selbst ein. Die Frage wird gestellt, **bevor** sie etwas nachlesen. Danach dürfen sie in der Applikation nachsehen.

| Nr. | Aufgabe | Frage | Richtig, wenn sinngemäß | Ziel |
|---|---|---|---|---|
| 1 | Archiv entpacken und GitVisualizer starten | – | Start ohne Hilfe, höchstens mit `START.txt` | PLT-3 |
| 2 | `git init uebung`, `cd uebung`, den Ordner in GitVisualizer öffnen | Was sehen Sie? | Noch kein Commit | UI |
| 3 | Datei `notizen.txt` mit einer Zeile anlegen | Warum ist die Datei nicht zu sehen? | Sie wurde noch nicht mit `git add` vorgemerkt | L4 |
| 4 | `git add notizen.txt` | Was hat sich geändert? | Die Datei ist im Index | L4 |
| 5 | `git commit -m "Erster"` | Wo ist die Datei jetzt? Was bedeuten `main` und `HEAD`? | Im Commit; Zeiger auf den Commit und auf den aktuellen Branch | L1, L2, L3 |
| 6 | Datei ändern, `git commit -am "Zweiter"` | Was bedeutet der Pfeil zwischen den Commits? | Der neue Commit verweist auf seinen Vorgänger | L1 |
| 7 | `git switch -c idee`, neue Datei `idee.txt` anlegen, `git add .`, `git commit -m "Idee"` | Warum ist `main` stehen geblieben? | Nur der aktuelle Branch bewegt sich | L2, L3 |
| 8 | `git switch main`, `notizen.txt` ändern, `git commit -am "Dritter"` | Wie viele Commits gehören zur Geschichte von `main`? | Drei, der Commit „Idee“ gehört nicht dazu | L2 |
| 9 | `git merge idee -m "Merge"` | Was ist an diesem Commit besonders? | Er hat zwei Eltern | L5 |
| 10 | `git reset --hard HEAD~1` | Ist der Merge-Commit verloren? | Nein, er ist noch da, aber nichts verweist mehr auf ihn | L7 |
| 11 | „Objects“ einschalten und den Inhalt von `notizen.txt` suchen | Wo steht der Name der Datei, wo ihr Inhalt? | Name im Tree, Inhalt im Blob | L8 |

Das Lernziel L6 (`origin/main`) braucht ein Remote und wird hier nicht geprüft.

## Abschlussfragen

1. Erklären Sie mit eigenen Worten, was ein Branch ist.
2. Was war am schwersten zu verstehen?
3. Was hat Sie überrascht oder gestört?
4. Auf einer Skala von 1 (gar nicht) bis 5 (sehr): Wie sehr hat die Anzeige geholfen, die Befehle zu verstehen?

## Protokoll pro Person

| Kürzel | System | Datum |
|---|---|---|
| P… | | |

| Aufgabe | Ohne Hilfe / mit Hinweis / nicht gelöst | Frage sofort richtig / nach Nachsehen / falsch | Beobachtungen, Zitate |
|---|---|---|---|
| 1 | | | |
| … | | | |

## Auswertung

- Eine Aufgabe gilt als bestanden, wenn mindestens vier von fünf Personen sie ohne Hinweis lösen und die Frage spätestens nach dem Nachsehen richtig beantworten. Bei mehr Personen gilt der gleiche Anteil.
- Jedes Problem, das bei mindestens zwei Personen auftritt, wird vor Version 1.0 behoben oder mit Begründung verschoben.
- Nach größeren Änderungen die betroffenen Aufgaben mit zwei bis drei neuen Personen wiederholen.

Dieser Maßstab ist ein Vorschlag, die Spezifikation legt keinen fest.
