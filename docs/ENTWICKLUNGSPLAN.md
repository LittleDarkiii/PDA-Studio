# PDA Studio: Analyse und Entwicklungsplan für die Erweiterung

Stand: 23.12.2026. Grundlage: `PDA_Studio_Projektbeschreibung.md` und der aktuelle Code. Die Phasen E0 bis E9 sind umgesetzt (siehe unten): Version 1.0.0.
Die Abschnitte 1 bis 3 beschreiben den Stand vor E1.

## Das Wichtigste in Kürze

- Die zwei Hauptwege (vorhandene Map, neue Karte) funktionieren. Sie sind aber nur beim Zeichnen verbunden.
- **Der größte Fehlbaustein:** Eine erzeugte Karte kann nicht im Editor geöffnet, nicht bearbeitet und nicht als `overview.dds` ausgegeben werden. Gemerkt werden nur ihre Einstellungen.
- **Zweiter Punkt:** Bei vorhandenen Maps kennt PDA Studio Straßen nur als 3D-Flächen, nicht als Linien. Straßenlängen und Straßenbearbeitung sind dort deshalb noch nicht möglich.
- Reihenfolge: erst absichern, dann gemeinsames Datenmodell, dann die Module.

## 1. Was bereits vorhanden ist

| Projekt | Aufgabe |
|---|---|
| `PdaStudio.Core` | Map-ZIP oder Ordner nur lesend analysieren, Ergebnis `MapModel` |
| `PdaStudio.Generator` | neue Karten erzeugen, Ergebnis `WorldPlan`, Geländeprüfungen, `dem.png`, `plan.json` |
| `PdaStudio.Render` | Zeichnen, Stile, Symbole, Korrekturen (`MapEdits`), Projektdatei, DDS, Test-Mod, I3D-Hintergrund |
| `PdaStudio.App` | Oberfläche (WPF): Dashboard, Projekte, Analyse, Editor, Export, Map Creator, Einstellungen |
| `PdaStudio.Cli` | Kommandozeile |
| `PdaStudio.Tests` | 100 automatische Tests |

Abhängigkeiten: App → Render → Generator → Core. Fremdbibliothek: SkiaSharp.

### Stand der zehn gewünschten Funktionen

| # | Funktion | Stand | Vorhanden | Fehlt | Größe |
|---|---|---|---|---|---|
| 1 | AI Map Assistant | fehlt | alle Einstellungen des Generators | Text → Einstellungen mit Bestätigung | mittel |
| 2 | Map Quality Control | teilweise | Warnungen der Analyse, Fehlliste, `TerrainChecks` für erzeugte Karten | eigene Seite, Schweregrade, Begründung, Sprung zur Stelle, Prüfungen für vorhandene Maps | mittel |
| 3 | Live Map Preview | teilweise | Editor zeichnet nach jeder Änderung neu (gemessen 2,1 s) | nur geänderte Ebenen neu zeichnen | mittel bis groß |
| 4 | Map Blueprint Export | teilweise | `plan.json`, `bauplan.png`, `dem.png` | dokumentiertes, versioniertes Format; Feld- und Seeflächen vollständig; Einstellungen dabei | klein |
| 5 | Map Statistics | teilweise | Feldanzahl, Feldfläche, Orte, Mapgröße | eigene Ansicht, Längen, Flächenanteile, Quelle und Genauigkeit je Wert | klein bis mittel |
| 6 | Custom Icon Studio | fehlt | eingebaute Symbole, Symbole setzen und verschieben | Import, Farbe und Größe, Bibliotheken, Zuweisung, Icon-Sets | mittel |
| 7 | Vorlagenverwaltung | teilweise | 4 Stile, eigene Stil-Datei mit Vorlage | Liste mit Vorschau, Autor, Version, Import und Export von Paketen | mittel |
| 8 | Terrain Visualizer | teilweise | Höhendaten beider Wege, Gelände-Schattierung | Höhenfarben, Höhenlinien, Steigung, Höhenprofil, Legende | mittel |
| 9 | Road Designer | fehlt | Straßen als Linien nur bei erzeugten Karten | Zeichnen, Kontrollpunkte, Breite, Kreuzungen, Kreisverkehr, Gelände anpassen | groß |
| 10 | PDA Version Control | fehlt | Rückgängig, automatisches Speichern | benannte Versionen, Sicherungspunkte, Wiederherstellen, Vergleich | mittel |

Die Größe ist ein Vergleich untereinander, keine Zeitangabe.

Aus der Projektbeschreibung außerdem vorhanden: Seeds, gemerkte Karten mit Vergleich, Straßennetz-Auswahl, Koordinatenanzeige im Editor.

## 2. Was darüber hinaus fehlt

- Erzeugte Karten als Projekt speichern, bearbeiten und als DDS ausgeben (bisher als G5 geplant).
- Teilbereiche neu erzeugen. **Hohes Risiko:** Der Generator baut die Karte als Ganzes, Stufe für Stufe.
- Erzeugen abbrechen, freie Kartengröße, manuell definierte Straßenverbindungen.
- Qualitätstest mit allen 8 Test-Maps und Installer (Meilenstein 8).
- Spieltest der Feldnummern-Regel (in `ANALYSE_UND_PLAN.md` noch offen).

## 3. Welche Systeme erweitert werden müssen

| System | Erweiterung |
|---|---|
| Projektdatei `.pdaproj` | Projektart (vorhandene Map oder erzeugt), gespeicherter `WorldPlan`, Versionen. Alte Projekte müssen sich weiter öffnen lassen. |
| `Session` | arbeitet mit beiden Projektarten |
| `MapEdits` | Änderungen an Straßen, Gewässern, Flächen |
| `MapAnalyzer` | Linien und Flächen mit Quelle und Sicherheit liefern |
| `MapRenderer` | Ebenen zwischenspeichern (Live-Vorschau), eigene Symbole |

## 4. Neue Module

| Modul | Inhalt | Wo |
|---|---|---|
| Kartendaten (`MapData`) | gemeinsames Modell, siehe unten | `Core` |
| Auswertung | Statistik, Qualitätsprüfung, Gelände-Analyse | neues Projekt `PdaStudio.Analysis` |
| Blueprint | Export im dokumentierten Format | `Render` |
| Versionen | Sicherungspunkte im Projekt | `Render` |
| Bibliothek | Symbole, Stile, Pakete | `Render` |
| Assistent | Text → Einstellungen | `Generator` |

### Das gemeinsame Datenmodell

`MapModel` (zum Zeichnen) und `WorldPlan` (Ergebnis des Generators) bleiben. Dazu kommt eine gemeinsame Beschreibung in Metern:

- Linien (Straße, Weg, Fluss) mit Breite und Klasse
- Flächen (Feld, Wald, See, Grundstück)
- Punkte (Hof, Verkauf, Produktion, Beschriftung)
- Höhenraster
- **je Element:** feste ID, Herkunft (Datei, Generator oder von Hand) und Sicherheit (gelesen, geschätzt, unbekannt)

```
vorhandene Map ─► MapAnalyzer ─┐
                               ├─► MapData + Änderungen ─► Statistik, Prüfung, Gelände, Blueprint
Einstellungen ─► Generator ────┘                        └─► MapModel ─► Zeichnen, DDS
                     └─► WorldPlan ─► I3D-Hintergrund (bleibt, wie er ist)
```

**Straßen bei vorhandenen Maps:** Aus den 3D-Flächen lassen sich keine verlässlichen Mittellinien ablesen. Ob Verkehrs-Splines in der i3d dafür taugen, wird an den Test-Maps untersucht. Bis dahin steht in der Statistik „unbekannt“, und der Road Designer zeichnet dort nur eine eigene Planungsebene. Die Original-Map wird nie geändert.

**I3D-Hintergrund:** Ein Test vergleicht vor und nach jedem Umbau die erzeugte `hintergrund.i3d` für feste Seeds. Sie muss gleich bleiben. Ein Umgebungs-Generator wird nicht gebaut.

## 5. Technische Abhängigkeiten

```
E0 Absichern
 └─ E1 Datenmodell + erzeugte Karten als Projekt
     ├─ E2 Statistik, Prüfung, Blueprint
     ├─ E3 Gelände-Ansicht
     ├─ E4 Versionen
     └─ E5 Live-Vorschau ─► E6 Road Designer und Bearbeiten
E7 Symbole und Vorlagen   (nach E1)
E8 Assistent              (unabhängig)
E9 Version 1.0            (am Ende)
```

## 6. Reihenfolge

| Phase | Inhalt | Du siehst am Ende | Fertig, wenn |
|---|---|---|---|
| **E0** | Sicherungsstand (Git), Vergleichstests für Kartenbild und Hintergrund, veraltete Dokumente und den Ordner `Programm` aktualisieren | nichts Sichtbares, aber Schutz vor Rückschritten | Tests laufen, ein Stand ist wiederherstellbar |
| **E1** | Datenmodell, Projektformat für beide Wege | erzeugte Karte im Editor öffnen und als DDS ausgeben | alte Projekte öffnen, Hintergrund unverändert |
| **E2** | Statistik, Qualitätsprüfung, Blueprint Export | zwei neue Ansichten und ein Export | jeder Wert nennt seine Quelle |
| **E3** | Terrain Visualizer | Höhenfarben, Höhenlinien, Steigung, Profil | Werte stimmen mit dem Höhenmodell |
| **E4** | Versionen | Stände benennen, vergleichen, zurückholen | Wiederherstellen ergibt dasselbe Bild |
| **E5** | Live-Vorschau | Änderungen erscheinen fast sofort | Zeiten vorher und nachher gemessen |
| **E6** | Road Designer, Zeichnen und Löschen | Straßen selbst planen | Gelände passt sich an, Rückgängig geht |
| **E7** | Icon Studio, Vorlagenverwaltung | eigene Symbole und Stil-Pakete | Paket lässt sich weitergeben und einlesen |
| **E8** | Map Assistant | Text eingeben, Vorschlag prüfen, erzeugen | funktioniert ohne Internet |
| **E9** | Test mit allen Maps, Installer | Version 1.0 | alle Test-Maps laufen durch |

Nach jeder Phase: Tests, Prüfung mit Bildern, Dokumentation und Stand hier eintragen.

## Stand E0: Absicherung (23.12.2026)

- Lokales Git-Repository im Ordner `PDA-Studio`, nichts wird hochgeladen. Ausgaben und Beispielbilder sind ausgenommen (`.gitignore`).
- Vergleichstests (`tests/PdaStudio.Tests/ComparisonTests.cs`): drei feste erzeugte Karten (Hintergrund, Höhenmodell, Plandaten, Kartenbild)
  und das Kartenbild von FS25_Rheinlaender. Die festgehaltenen Werte stehen in `vergleich.json` und gelten für diesen Rechner.
- `DESIGN.md` beschreibt wieder das aktuelle Aussehen, `Programm\` enthält die aktuelle Fassung.

Tests laufen lassen:

```powershell
$env:PDA_TEST_MAPS='H:\LS25Mods'; dotnet test tests\PdaStudio.Tests -c Release
```

Ist eine Änderung am Ergebnis gewollt: einmal mit `$env:PDA_VERGLEICH_NEU='1'` laufen lassen, Bilder ansehen, `vergleich.json` mit sichern.
Danach die Variable wieder entfernen (`Remove-Item Env:PDA_VERGLEICH_NEU`).

Programm neu bereitstellen:

```powershell
dotnet publish src\PdaStudio.App -c Release -r win-x64 --self-contained false -o Programm
```

## Stand E1: Datenmodell und erzeugte Karten als Projekt (23.12.2026)

- **Map Creator → „Im Editor bearbeiten“** legt ein Projekt an. Die fertige Karte liegt vollständig in `<Name>.pdaplan` neben
  `<Name>.pdaproj` (`PlanStore`). Beide Dateien gehören zusammen. Ein späterer, verbesserter Generator ändert die Karte nicht.
- Im Editor wie bei einer vorhandenen Map: Symbole, Beschriftungen, Feldnummern, Ebenen, Stil, Rückgängig.
- Export: `overview.dds` mit 4096 × 4096 Pixeln, PNG, dazu Höhenmodell, Hintergrund, Bauplan und Plan.
  Das Kartenbild darin enthält die Korrekturen; `dem.png`, Hintergrund und `plan.json` stammen unverändert aus dem Generator.
- Gemeinsames Datenmodell `MapData` (`Core`), gefüllt von `MapDataBuilder` (`Render`), abrufbar über `Session.Data()`.
  Bei vorhandenen Maps stehen Straßen, Gewässer und Wald als „unbekannt“ darin. Verwendet wird es ab E2.
- Alte Projekte öffnen wie bisher. Die Vergleichswerte aus E0 sind unverändert.

Noch offen: Die `overview.dds` einer erzeugten Karte ist noch nicht im Spiel ausprobiert. Verschieben oder Ändern von Straßen,
Feldern und Flüssen folgt in E6.

## Stand E2: Statistik, Qualitätsprüfung, Blueprint Export (23.12.2026)

Neues Projekt `PdaStudio.Analysis` (nur von `Core` abhängig). Beide Seiten arbeiten auf `MapData`.

- **Statistik:** jede Zahl mit Herkunft und Genauigkeit. Bei vorhandenen Maps sind Straßen- und Weglängen, Gewässer,
  Waldfläche, Grünland und Gebäudezahl „unbekannt“.
- **Qualität:** Felder (außerhalb, sehr klein, Umriss, doppelte Nummern, Überlappung), mehr als 254 Farmlands, Standorte und
  Texte, fehlendes Höhenmodell oder PDA-Datei, nicht lesbare Objekte, nicht zugeordnete Materialien, Geländeprüfung des
  Generators. „Auf der Karte zeigen“ springt zur Stelle.
- **Blueprint:** `*.blueprint.json`, beschrieben in [BLUEPRINT.md](BLUEPRINT.md).
- Feldumrisse vorhandener Maps, die sich kreuzen, sind meist Absicht (Teilflächen, Aussparungen) und nur ein Hinweis.
  Die Flächenberechnung zählt solche Teile richtig.
- Geprüft an 7 Maps: 0 Fehler, je 1 Warnung (nicht lesbare Objekte anderer Mods).
- Waldumrisse werden jetzt mit der erzeugten Karte gespeichert. In E1 angelegte `.pdaplan`-Dateien haben keine; ihr
  Blueprint enthält bei Wäldern nur Mitte und Größe.

Nicht geprüft werden Kreuzungen, Sackgassen und Lücken im Straßennetz; das folgt mit dem Road Designer (E6).

## Stand E3: Gelände-Ansicht (23.12.2026)

Neue Seite **Gelände**, für vorhandene Maps und erzeugte Karten. Rechnung in `Analysis/TerrainAnalysis`, Bild in
`Render/TerrainPicture`; Grundlage ist allein das Höhenmodell.

- Darstellungen: Höhen (drei Farbskalen), Steigung (0–3, 3–8, 8–15, 15–25, über 25 %), Täler und Kuppen (Höhe gegenüber
  dem Mittel der Umgebung, 100 m nach jeder Seite). Höhenlinien automatisch oder fest, Schattierung, Karte durchscheinend.
- Höchster und tiefster Punkt sind markiert. Unter der Karte stehen Koordinaten, Höhe und Steigung an der Maus.
- Höhenprofil: Linie von A nach B ziehen. Das steilste Stück wird über etwa 10 m gemessen.
- „Ansicht als Bild speichern“ schreibt das Geländebild (ohne Profillinie und ohne durchscheinende Karte) in den Exportordner.
- Zeichnen dauert bei den geprüften Maps (bis 4097 × 4097 Höhenwerte) unter 0,7 s.

Die Steigungsklassen sind eine eigene Einteilung zur Orientierung, keine Regel des Spiels. Das Bild hat 1024 Pixel;
feinere Unebenheiten als ein Pixel (2 bis 8 m je nach Mapgröße) zeigt es nicht, die Werte an der Maus und im Profil
kommen aber aus dem vollen Höhenmodell.

## Stand E4: Versionen (23.12.2026)

Neue Seite **Versionen**. Jede Version ist eine kleine Datei im Ordner `<Name>.versionen` neben dem Projekt (`VersionStore`).

- Eine Version enthält Stil, Ebenen, Schalter, alle eigenen Änderungen, das Vorschaubild und den Inhalt einer eigenen
  Stil-Datei. Die Map bzw. die erzeugte Karte gehört nicht dazu.
- Speichern mit Namen, Vergleichen (Bild damals und jetzt, Liste der Änderungen), Zurückholen, Umbenennen, Löschen.
- Von selbst gesichert: der Stand beim Öffnen (vor der ersten Änderung) und der Stand vor jedem Zurückholen.
  Höchstens 20 automatische; benannte bleiben immer. Umbenennen macht aus einer automatischen eine bleibende.
- Wurde die eigene Stil-Datei inzwischen geändert, legt das Zurückholen den alten Stil neben die Versionen; die Datei
  selbst bleibt unverändert.
- „Speichern unter“ nimmt die Versionen mit. Wer ein Projekt von Hand verschiebt, nimmt den Ordner mit.

Wenn der Road Designer (E6) erzeugte Karten ändern kann, müssen Versionen auch den Plan sichern.

## Stand E5: Live-Vorschau (23.12.2026)

Die Vorschau zeichnet nach einer Änderung nicht mehr alles neu. `RenderCache` behält Bäume, Bodenbelag, Gebäude und
Straßen als eigene Ebenen; einfarbige Ebenen nur als Form (1 Byte je Bildpunkt), die Farbe kommt beim Auflegen dazu.
Zusätzlich wird das Vorschaubild schneller (weiterhin verlustfrei) gepackt.

Gemessen bei 2048 Bildpunkten auf diesem Rechner (Zeichnen + Packen, gerundet):

| Map | vorher, jede Änderung | nachher, Änderung | nachher, neue Farben / Stil |
|---|---|---|---|
| Rheinlaender | 2,2 s | 0,4 s | 0,5 s |
| Deutschland | 2,9 s | 0,4 s | 0,4 s |
| SchwesingBahnhof | 9,2 s | 0,4 s | 0,5 s |
| Lieshof | 4,8 s | 0,4 s | 0,4 s |

- Unverändert langsam: das erste Bild nach dem Öffnen (bis etwa 8 s), ein Stil mit anderer Straßenrandbreite beim
  ersten Mal, der Wechsel eines Bodenmaterials (dabei wird die Map neu gelesen) und der Export.
- Der Export zeichnet ohne Zwischenspeicher; sein Bild ist Pixel für Pixel dasselbe wie vor E5 (geprüft an
  Rheinlaender). Die Vorschau weicht davon höchstens um wenige Helligkeitsstufen ab.
- Speicherbedarf der Ebenen: ungefähr 50 MB.
- Wenn E6 Straßen änderbar macht, muss dabei der Zwischenspeicher geleert werden: er erkennt nur ein neues
  Kartenobjekt, keine Änderung innerhalb desselben.

## Stand E6: Road Designer (23.12.2026)

Im PDA-Editor gibt es zwei neue Werkzeuge: **Straße zeichnen** und **Kreisverkehr setzen**. Mit „Auswählen“ lassen sich
Straßen anklicken, an Punkten verändern, in Art und Breite umstellen und löschen.

- **Erzeugte Karten:** Das Gelände passt sich an, über Wasser entsteht eine Brücke, Häuser und Bäume im Weg verschwinden,
  Höhenmodell und Export enthalten den neuen Stand. Abgelehnt wird eine Straße durch einen See, über den Kartenrand oder
  mit mehr als 10 m Abtrag oder Aufschüttung.
- **Vorhandene Maps:** nur eine Planungsebene in der Vorschau, nicht im Export. Die Map wird nicht geändert.
- **Speicherung:** Die Änderungen stehen als Liste im Projekt (`RoadEdit`) und werden bei jedem Öffnen auf die
  unveränderte `.pdaplan` angewendet. Rückgängig und Versionen gelten deshalb ohne Zusatz auch für Straßen.
- Eine Änderung dauert auf einer 2048er Karte etwa 2,4 s.

Grenzen:

- Es entstehen keine Straßenobjekte für den GIANTS Editor, nur Gelände und Plandaten.
- Felder und Wälder werden unter einer neuen Straße nicht neu zugeschnitten; die Qualitätsseite weist darauf hin.
- Ein Kreisverkehr lässt sich nicht verschieben oder in der Größe ändern, nur löschen und neu setzen.
- Wird eine selbst gezeichnete Straße gelöscht, ist alles wie vorher. Wird eine Straße der erzeugten Karte gelöscht, bleibt ihr eingeebneter Untergrund im Gelände.

## Stand E7: Eigene Symbole und Stil-Pakete (24.12.2026)

Neue Seite **Symbole & Vorlagen**.

- **Symbole:** Bilder (PNG, JPG, BMP, WEBP) importieren, auf höchstens 128 Bildpunkte verkleinert. Name, Gruppe, Größe,
  Farbe der Scheibe (oder ohne) und „weiß einfärben“. Zuweisen an alle Standorte einer Art oder, im PDA-Editor, an einen
  einzelnen Standort. SVG wird nicht gelesen.
- Ein Projekt trägt seine benutzten Symbole selbst (`MapEdits.Icons`). Es braucht die Bibliothek nicht, und Rückgängig
  und Versionen gelten auch dafür.
- **Pakete** (`*.pdapaket`, ein ZIP): Kartenstil wie gerade sichtbar, Symbole samt Zuweisung nach Art, Name, Autor,
  Version, Beschreibung und ein kleines Vorschaubild der eigenen Karte. Zuweisungen an einzelne Standorte gehören nicht
  dazu, weil sie nur zu einer Map passen.
- Einlesen zeigt erst den Inhalt, dann wird übernommen. Gelesen werden nur die erwarteten Einträge in den Speicher; kein
  Name aus der Datei wird zu einem Pfad. Stil und Bilder werden geprüft.
- Vor dem Anwenden einer Vorlage wird der Stand als Version gesichert.
- Ein Online-Marktplatz ist nicht gebaut.

## Stand E8: Map Assistant (24.12.2026)

Im Map Creator oben: Beschreibung in eigenen Worten → **Vorschlag** → erst nach Bestätigung werden die Einstellungen
übernommen (und auf Wunsch die Karte erzeugt).

- Kein KI-Dienst, kein Internet: `Generator/Assistant.cs` sucht nach bekannten deutschen Stichwörtern (Größe, Landschaft,
  Gewässer, Felder, Wald, Orte, Höfe, Straßen, Kartenstil, Seed). Was nicht genannt wird, bleibt wie eingestellt.
- Der Vorschlag nennt auch, was der Generator nicht kann (z. B. Eisenbahn, Meer) oder nur ungefähr kann, und welche
  Satzteile nicht verstanden wurden. Grenze der Methode: ungewöhnliche Sätze können falsch gelesen werden; deshalb wird
  nichts ohne Bestätigung übernommen.
- Nach dem Erzeugen steht unter „Anders als gewünscht“, wenn weniger Orte oder Höfe Platz hatten oder kein Wald entstanden ist.
- Eine optionale KI-Anbindung ist nicht gebaut.

## Stand E9: Alle Test-Maps und Installer (24.12.2026)

**Test-Maps:** alle 15 Maps aus `LS25Mods` (8 ZIPs) und `LS25Mods2` (7 Ordner) werden gelesen und gezeichnet,
Qualitätsprüfung ohne Fehler. Die Warnungen betreffen Objekte aus Mods, die nicht installiert sind. Vier bis fünf der
Ordner-Maps sind erst angefangen (Gelände und wenige Wege) und sehen entsprechend leer aus.

**Behobener Fehler:** Bei GreenRiver25 lag die ganze Map „unter Wasser“: Das Gelände ist dort flach auf 90,0 m, und eine
Wasserfläche der Vorlage liegt genau gleich hoch. Liegt jetzt ein großer Teil einer Wasserfläche (mindestens 2 % der
Map) genau auf Bodenhöhe, sind dort nur echte Vertiefungen nass. Die Bilder der übrigen Test-Maps bleiben wie vorher.

**Installer:** `installer\build.ps1` baut `Installer-Ausgabe\PDA-Studio-1.0.0-Setup.exe` (Inno Setup, pro Benutzer,
ohne Admin-Rechte, bringt .NET mit). Projekte und Einstellungen liegen in `Dokumente\PDA Studio` und bleiben beim
Deinstallieren erhalten. Die Setup-Datei ist **nicht signiert**: Windows zeigt bei anderen Nutzern eine Warnung
(„Der Computer wurde durch Windows geschützt“). Geprüft auf diesem Rechner, nicht auf einem frischen Windows.

**Noch offen:** Spieltest der erzeugten `overview.dds` und der Feldnummern; Ziehen mit der Maus (Höhenprofil, Straßen)
wurde nicht von Hand ausprobiert.

## Entscheidungen und Begründungen

| Entscheidung | Warum |
|---|---|
| C#, WPF und SkiaSharp bleiben | funktioniert, kein Anlass zum Wechsel |
| Gemeinsames Modell ergänzt, ersetzt nichts | Analyse, Zeichnen und Hintergrund laufen weiter |
| Road Designer erst nach der Live-Vorschau | Zeichnen mit 2 s Wartezeit je Änderung ist unbrauchbar |
| Assistent zuerst ohne KI-Dienst (deutsche Stichwörter) | keine Kosten, kein Schlüssel, läuft offline. Ein KI-Dienst kann später als Zusatz folgen. |
| Kein Online-Marktplatz | braucht einen Server und Pflege; Pakete als Datei reichen zunächst |
| Kein Export von Spielstraßen | erst, wenn das Format an echten Beispielen geprüft ist |
