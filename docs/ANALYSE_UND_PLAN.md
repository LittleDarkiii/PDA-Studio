# PDA Studio: Analyse, Architektur und Entwicklungsplan

Dieses Dokument ist die ursprüngliche Untersuchung der Map-Dateien und der Verlauf der Meilensteine 1 bis 7.
**Aktueller Stand und nächste Schritte: `ENTWICKLUNGSPLAN.md`.** Aussehen: `DESIGN.md`.

## Das Wichtigste in Kürze

- **Das Ziel ist machbar.** Feldgrenzen aus den Map-Dateien liegen deckungsgleich auf der Original-PDA (geprüft an zwei Maps).
- **Meilenstein 1 ist bestanden:** Asphaltstraßen, Seen und Flüsse lassen sich aus der verschlüsselten Geometrie-Datei lesen und liegen an der richtigen Stelle (Ruhwinkel, Lieshof, Rheinlaender).
- **Vorschlag:** ein Windows-Programm in C#, Kartenlogik und Oberfläche getrennt.

## 1. Was untersucht wurde

8 Map-Mods aus `H:\LS25Mods` (nur gelesen): Deutschland, Hohenwiek, Lieshof, Multimap, Rheinlaender, Ruhwinkel, SchwesingBahnhof, Seeblick. Dazu der Spielcode aus `H:\Farming Simulator 2025\sdk\debugger\gameSource.zip` (Spielversion 1.26).

Am tiefsten geprüft wurde Ruhwinkel. Nicht alles gilt automatisch für jede Map.

## 2. Aufbau einer LS25-Map

Alle 8 Maps liegen als ZIP vor. Die Ordnernamen sind bei jeder anders (`maps/`, `map/`, `config/`). PDA Studio darf deshalb keine Pfade voraussetzen, sondern folgt den Verweisen:

```
modDesc.xml                 -> nennt die Haupt-XML der Map
  map.xml                   -> Größe (2048 oder 4096 m), PDA-Bild, Verweise
    map.i3d                 -> 3D-Szene: Felder, Bäume, Objekte, Terrain-Ebenen
      map.i3d.shapes        -> Geometrie (binär, verschlüsselt, Version 10)
      data/*_weight.png     -> Bodenbemalung je Textur
      data/dem.png          -> Höhenmodell (16 Bit)
      data/*.grle           -> Info-Ebenen, z. B. Farmlands
      data/*.gdm            -> Feldfrüchte, Bodenzustand
    farmlands.xml           -> Grundstücke und Preise
    fields.xml              -> bei Ruhwinkel leer! Felder stehen in der i3d
    placeables.xml          -> vorplatzierte Gebäude
```

`$data/...`-Verweise zeigen ins Spielverzeichnis. PDA Studio braucht also auch den Pfad zur LS25-Installation.

PDA Studio soll sowohl entpackte Map-Ordner als auch ZIP-Dateien öffnen.

## 3. Woher jedes Kartenelement kommt

**Belegt** = an echten Daten gesehen. **Plausibel** = Daten vorhanden, Darstellung noch nicht geprüft. **Offen** = noch unbekannt.

| Element | Quelle | Stand |
|---|---|---|
| Feldgrenzen | `polygonPoints` in der i3d | Belegt (Ruhwinkel, Lieshof) |
| Feldnummern | Farmland-ID unter dem Feld; Position: `nameIndicator` | Plausibel, siehe unten |
| Grundstücksgrenzen | `infoLayer_farmlands.grle` | Belegt (Ruhwinkel) |
| Waldwege | Bodenbemalung | Belegt (Ruhwinkel) |
| Feldwege zwischen Äckern | Bodenbemalung, evtl. weitere Quellen | Teilweise / offen |
| Hofflächen, Betonplätze | Bodenbemalung | Belegt (Ruhwinkel) |
| Asphaltstraßen | 3D-Modelle, erkannt am Material | Belegt (3 Maps) |
| Seen, Flüsse | Wasser-Modelle, mit `dem.png` auf die Uferlinie zugeschnitten | Belegt (3 Maps), Ufer noch etwas zu klein |
| Bäche | vermutlich eingebundene Teile aus dem Spielordner (`creek*.i3d`) | Offen |
| Wald | Koordinaten tausender Baum-Objekte in der i3d | Plausibel |
| Gelände-Schattierung | `dem.png` | Plausibel |
| Gebäude | `placeables.xml` und feste Objekte in der i3d; Umrisse aus der Geometrie | Positionen plausibel, Umrisse offen |
| Höfe, Produktionen, Verkauf, Tankstellen | Placeable-XMLs (Typ, Hotspots), i3d-Trigger | Offen |
| Feldfrüchte (später) | `densityMap_fruits.gdm` | Plausibel |

Die Kollisions- und Masken-Ebenen waren bei Ruhwinkel in der Stichprobe leer. Sie taugen dort nicht als Ersatz für Straßen oder Gebäude.

**Feldnummern:** Die Objektnamen (`field1`, `field2`) stimmen nicht immer. Ruhwinkel 97 von 97, Hohenwiek 150 von 150, Lieshof 211 von 212, Deutschland nur 5 von 84. Der Spielcode (`FieldManager.lua`) ordnet Felder über die Farmland-ID zu. Diese Regel verwenden wir vorerst. Bestätigt wird sie in Meilenstein 3 im Spiel, am besten mit Deutschland, weil sich dort beide Nummern unterscheiden.

### Beweisbilder

- `beweis_ruhwinkel.png`: Original-PDA mit ausgelesenen Feldgrenzen (gelb) und Farmland-Grenzen (rot).
- `beweis_lieshof.png`: dasselbe für die Feldgrenzen auf einer 4096-m-Map.

## 4. Das PDA-Format (nichts davon ist erfunden)

- Datei `overview.dds`, Kompression **DXT1**, ohne Mipmaps. 7 Maps haben 4096 × 4096 Pixel, SchwesingBahnhof hat 8192 × 8192.
- **Die spielbare Fläche ist nur die Bildmitte (50 %).** Rundherum liegt Umland. Belegt im Spielcode: `IngameMap.lua`, Offset 0,25 und Faktor 0,5.
- Formel: `Bildpixel = ((Weltkoordinate + Mapgröße/2) / Mapgröße * 0,5 + 0,25) * Bildbreite`
- In der `map.xml` steht oft `overview.png`, die Datei im Mod heißt aber `overview.dds`.
- Die **Feldnummern zeichnet das Spiel laut Kommentar in `Field.lua` selbst**. Deshalb sind eingebrannte Nummern und Symbole beim Spiel-Export standardmäßig **aus**, sonst erscheinen sie doppelt. Für Poster oder Discord kann man sie einschalten.

## 5. Wie die Auswertung zuverlässig wird

1. **Ein gemeinsames Koordinatensystem in Metern.** Jeder Leser rechnet sofort dorthin um, mit allen übergeordneten Verschiebungen und Drehungen.
2. **Maßstab immer aus den Dateien ableiten.** Die Auflösungen schwanken stark (Farmland-Ebene: 1024 bis 8192).
3. **Mehrere Quellen pro Element,** jeweils mit Vertrauenswert. Beispiel Straßen: 3D-Modell, Verkehrs-Spline, Bodenbemalung.
4. **Nichts erraten.** Unsicheres landet im Analyzer als „bitte prüfen“. Was nicht lesbar ist, wird als fehlend gemeldet.
5. **Gegenprobe** gegen die Original-PDA als halbtransparente Ebene.
6. **Test-Maps:** alle 8 laufen bei jeder Änderung automatisch durch.

## 6. Tech-Stack

| Baustein | Vorschlag | Warum |
|---|---|---|
| Sprache | C# mit .NET 10 (Langzeit-Version) | schnell, gut für große Binärdaten |
| Oberfläche | WPF | ausgereift unter Windows 10 und 11 |
| Zeichnen | SkiaSharp | hochwertige Vektorgrafik, Vorschau und Export aus demselben Code |
| Export | eigener DXT1-Schreiber oder geprüfte Bibliothek | genau das Format des Spiels |
| Projektdatei | `.pdaproj` (ZIP mit JSON) | speichert Einstellungen und manuelle Korrekturen |

### Architektur

```
[Leser]  modDesc, XML, i3d, shapes, GRLE/GDM, PNG
   |
[Kartenmodell]  Felder, Straßen, Wasser ... in Metern, mit Quelle und Vertrauenswert
   |                <- manuelle Korrekturen (getrennt gespeichert)
[Renderer]  Ebenen + Design-Preset
   |
[Exporter]  overview.dds / PNG          [Prüfer]  Qualitätskontrolle
   |
[Oberfläche]  Dashboard, Analyzer, Editor, Export
```

Manuelle Korrekturen liegen getrennt von den Analysedaten. So gehen sie bei einer neuen Analyse (nach Map-Änderungen) nicht verloren. Die Trennung erlaubt später auch LS22 oder Nachfolger als zusätzliche Leser.

**Originaldateien bleiben unangetastet.** Exportiert wird standardmäßig in einen eigenen Ordner. Direkt in einen Map-Ordner nur nach Bestätigung und mit Sicherungskopie der alten `overview.dds`.

## 7. Die Geometrie-Datei und die Lizenz

GIANTS verschlüsselt `.i3d.shapes`. Das war das Hauptrisiko und ist im Test gelöst (Abschnitt 9).

**Lizenz:** Der Python-Decoder aus dem Test steht unter GPL-3.0. Er ist aber eine Übertragung von C#-Code, der unter **MIT** steht: [i3d-to-objx](https://github.com/nadine-brinkmann/i3d-to-objx), ein Ableger von [I3DShapesTool](https://github.com/Donkie/I3DShapesTool). Laut README ist er für FS22 und FS25 gedacht und passt direkt zu C#.

**Empfehlung:** PDA Studio baut auf dem MIT-Code auf. Dann bist du bei der Lizenz frei, nur der MIT-Hinweis muss beiliegen. In Meilenstein 2 umgesetzt: Alle 8 Test-Maps werden ohne Fehler gelesen. Die Lücke im Vorlagencode (fehlende 2-Byte-Ausrichtung nach Materialnamen) ist in unserem Leser behoben.

Fremde Maps: Nur für eigene Maps verwenden oder mit Erlaubnis des Map-Autors.

## 8. Meilensteine

| Nr. | Inhalt | Du siehst am Ende |
|---|---|---|
| 1 ✅ | **Machbarkeitstest** Straßen und Wasser aus der Geometrie (bestanden) | Überlagerungsbild Ruhwinkel. Ja/Nein-Entscheidung |
| 2 ✅ | Kern: Map öffnen, Felder, Farmlands, Wege, Wald, Gelände | erste automatisch erzeugte Karte als Bild |
| 3 (Spieltest offen) | DXT1-Export | **deine Karte im Spiel im PDA** |
| 4 ✅ | Gebäude, Höfe, Produktionen, Verkaufsstellen | vollständigere Karte, Fehlliste |
| 5 ✅ | Design-Presets (Kartografie, Minimal, LS-Klassik, Satelliten-Stil) | dieselbe Map in mehreren Stilen |
| 6 ✅ | Oberfläche: Dashboard, Analyzer, Projekte, Autospeichern | bedienbares Programm |
| 7 ✅ | Editor: Ebenen, Farben, Beschriftungen, Symbole | eigene Anpassungen |
| 8 | Qualitätskontrolle, Test mit allen 8 Maps, Installer | Version 1.0 |

Später: Feldfrüchte, Legenden, eigene Icons, mehrere Designs pro Map, Vergleichsansicht.

## 9. Ergebnis Meilenstein 1 (Machbarkeitstest)

Verwendet: die drei Decoder-Dateien aus `blender-i3d-importer` (vorher gelesen, reines Python, nur als Test im Temp-Ordner, nichts davon im Projekt).

| | Ruhwinkel | Lieshof |
|---|---|---|
| Einträge in der Geometrie-Datei | 851 | 5027 |
| Modelle / Splines gelesen | 758 / 89 | 4236 / 780 |
| Unbekannte Einträge (Typ 3, übersprungen) | 4 | 11 |

- **Straßen:** Bei Ruhwinkel deckungsgleich, inklusive Wegen, die in der Original-PDA kaum sichtbar sind (`test_m1_strassen_ruhwinkel.png`). Bei Lieshof die Asphaltstraßen; die vielen hellen Feldwege fehlen noch (`test_m1_strassen_lieshof.png`).
- **Wasser:** Die Modelle sind teils rechteckige Flächen unter dem Gelände. Erst der Vergleich mit dem Höhenmodell ergibt das richtige Ufer (`test_m1_wasser_ruhwinkel.png`).
- **Folge für Meilenstein 2:** Verweise auf Teile aus dem Spielordner (`$data/...`) müssen aufgelöst werden.
- **Geschwindigkeit:** Das Entschlüsseln dauerte im Python-Test 47 s (Ruhwinkel) und 180 s (Lieshof). Im Programm muss das schneller werden und zwischengespeichert werden.

**Dritte Map (Rheinlaender, anderer Aufbau):** Asphaltstraßen samt Brücke und der Fluss werden erkannt (`test_m1_strassen_rheinlaender.png`). Helle Feldwege und die Bahnstrecke nicht, dünne Bäche nur lückenhaft. Dekodieren: 427 s.

**Wie Straßen und Wasser erkannt werden:** über eine von Hand geschriebene Wortliste für Material, Textur und Shader (`fahrbahn`, `road`, `asphalt`, `junction`, `oceanShader`). Andere Maps können andere Namen nutzen. Deshalb bekommt der Analyzer eine Liste aller Materialien, in der man „Straße“ oder „Wasser“ zuweist; die Zuordnung wird gespeichert.

**Zu beachten in Meilenstein 2:** Der Test ignoriert gebündelte Modelle (Merge-Groups). Deren Punkte können im lokalen Koordinatensystem liegen und würden dann an falscher Stelle landen.

Testskripte: Ordner `spike/`.

## 10. Ergebnis Meilenstein 2 (Kern in C#)

Programm öffnet ZIP oder Ordner (nur lesend), analysiert und zeichnet die Karte. Alle 8 Test-Maps laufen durch, je einige Sekunden. Ergebnisbilder: Ordner `m2/`. 45 automatische Tests (Stand neues Design) (`tests/`).

Aufruf:

    dotnet src/PdaStudio.Cli/bin/Release/net10.0/PdaStudio.Cli.dll <map.zip|Ordner> --out <Zielordner> --check

`--check` erzeugt zusätzlich die Überlagerung mit der Original-PDA (`*_vergleich.png`), `*_bericht.json` listet Fakten, Warnungen und nicht zugeordnete Materialien.

**Geprüft:** Feldanzahl auf vier Maps (97, 212, 150, 84) und Lage von Feldern, Straßen und Wasser per Sichtprüfung der Überlagerungen. Typ 3 in der Geometrie-Datei sind Navigationsnetze (Anzahl stimmt bei Ruhwinkel 4 und Lieshof 11 überein); sie werden nicht gebraucht. Die Überlagerung zeigt Wasserflächen unbeschnitten, die fertige Karte beschneidet breite Flächen mit dem Gelände.

**Grenzen:**

- Gebündelte (skinned) Straßen-/Wassermodelle werden übersprungen: je 2 bei Hohenwiek und Rheinlaender.
- Bahnstrecken sind keine eigene Ebene (je nach Map als grauer oder brauner Streifen).
- Gemalte Straßen (z. B. Deutschland) wirken lückig und unscharf gegenüber modellierten.
- Multimap: an Flussbrücken hat die Straße kleine Lücken (Brückenmodell wird nicht als Straße erkannt).
- Gebäude fehlen noch (Meilenstein 4).
- Kein exakter Punktvergleich zwischen C#- und Python-Decoder; gleiche Anzahlen und passende Lage sprechen für die Richtigkeit.

## 11. Meilenstein 3: Export (technisch geprüft, Spieltest offen)

- `--export` schreibt nur die PDA-Datei (DXT1, 1 Mip-Stufe, gleiche Größe wie das Original) in den Zielordner.
- `--testmod` schreibt zusätzlich eine Kopie des Mods als `<Name>_PDATest.zip`. Geändert sind nur die PDA-Datei und der Titel („(PDA-Test)“).
- Ziel ist die Datei, die `imageFilename` in der map.xml nennt (als .dds). Die Spielfläche liegt in der Bildmitte (halbe Kantenlänge); der Rand ist eine abgedunkelte, weiche Kopie der Karte.
- Originale werden nur gelesen. Vorhandene Dateien werden nicht überschrieben, der Zielordner darf nicht bei der Original-Map liegen.
- Maps, die auf ihren eigenen Mod-Namen verweisen (Ruhwinkel), werden für eine umbenannte Kopie abgelehnt.
- Der Rand des Originalbilds (bei manchen Maps Legende, Logos) und in das Original eingezeichnete Hof-Buchstaben gehen verloren.

Geprüft mit Rheinländer: gleiche Dateiliste wie das Original, nur `overview.dds` und `modDesc.xml` geändert, Überlagerung deckungsgleich, Original unverändert.

## 12. Gebäude, Objekte und Pflaster (nach dem ersten Spieltest)

- Gebäude und Objekte werden aus den 3D-Modellen von oben gezeichnet (höchste Fläche gewinnt, Licht von Nordwesten). Quellen: Map-i3d, Verweise darin, platzierte Objekte (`defaultPlaceablesXMLFilename`), auch aus installierten Abhängigkeits-Mods im selben Ordner.
- Weggelassen: Bewuchs, Schnee, Decals, Innenräume, Leitungen, fahrende Objekte (Schiffe, Züge), alles unter 1,2 m Höhe oder 12 m² Fläche. Brücken werden grau statt ziegelrot gezeichnet.
- Dachfarben: je Dreieck aus der Textur des Modells (DDS BC1/BC3/BC7, PNG), bei Spielgebäuden mit dem `colorScale`-Farbwert wie im `buildingShader.xml`. Sehr dunkle Farben werden etwas aufgehellt, sehr helle gedämpft. Die bei platzierten Gebäuden eingestellte Farbe (`colorConfigurations`, Farbnamen aus `brandMaterialTemplates.xml`) wird nur dort übernommen, wo der genannte Material-Platz genauso heißt wie ein Material im Modell. Bei anderen Modellen (z. B. `garageSmall` aus dem Spiel) ist die Zuordnung ungeklärt, dort gilt die Farbe aus dem Modell.
- Pflaster: Bodenebenen `cobblestone`, `pflaster`, `kopfstein`, `rockfloortiles` erscheinen als Straße. Der Bericht listet Bodenebenen ohne Regel (`UnusedLayers`).
- „Gebündelte“ Modelle (skinned) werden nicht gelesen; an ihrer Stelle wird die vereinfachte Modellstufe (LOD) gezeichnet, falls vorhanden.
- Pfade mit `$mapdir$` und `$moddir$<Name>` werden aufgelöst.
- Grenzen: Nicht installierte Abhängigkeits-Mods werden im Bericht genannt (besonders Schwesing Bahnhof, Multimap).

## 13. Meilenstein 4: Orte

- Höfe, Verkaufsstellen, Produktionen, Tankstellen, Tierhaltung, Händler, Einkauf, Ladestationen und Lager kommen aus `type` und `hotspot type` der Placeable-XML. Aus Datei- oder Objektnamen wird keine Funktion geraten.
- Fest in die Map eingebaute Orte (`isPreplaced`) werden über `uniqueId` und `xmlFilename` am Knoten der Map-i3d zugeordnet.
- Position wie im Spiel: jede `worldPosition` oder der `linkNode` des Kartenpunkts, sonst die Platzierung. Bei 0/0 ohne Angabe oder außerhalb der Map gibt es kein Symbol, nur einen Hinweis.
- Jeder Ort bekommt ein Symbol, nur dicht stehende Lager teilen sich eines. Überlappende Symbole rücken höchstens eine Symbolbreite zur Seite, mit Strich zum echten Punkt. Gezeigt wird die wichtigste Funktion eines Orts.
- Symbole (selbst gezeichnet) nur mit `--symbols`. Im Spiel-Export sind sie aus, weil das Spiel eigene Symbole anzeigt.
- Der Bericht (`_bericht.json`) listet `Places` und `MissingObjects` (Fehlliste).
- Grenzen: Namen, die nur das Spiel kennt (`$l10n_`), erscheinen als Dateiname. Orte, deren Placeable-Datei nicht lesbar ist (fehlende Mods), fehlen. Lager und Tierhaltung liegen auf Höfen dicht; welche Arten sichtbar sind, wird im Editor einstellbar (Meilenstein 7).

## 14. Meilenstein 5: Stile

- `--stil agrar` (Standard), `minimal`, `klassik`, `satellit` oder eine eigene `.json`-Datei.
- Eigener Stil: `--stil-vorlage datei.json` schreibt `basis` und alle Einstellungen als Kommentarzeilen (vorhandene Dateien werden nicht überschrieben). Wirksam ist nur, was man ohne `//` einträgt. Tippfehler werden gemeldet.
- Einstellbar: Farben, Linienbreiten, Schrift und Größe der Feldnummern, Symbolgröße, ausgeblendete Symbolarten, Schatten, Geländerelief, Körnung, Furchen.
- `satellit` ist eine gezeichnete Optik, kein Luftbild. Feldfarben und Furchen sind Dekoration und sagen nichts über die angebaute Frucht.
- `klassik` ist dem Aussehen der Spielkarte nachempfunden, kein Original-Stil des Spiels.
- Stile gelten auch für `--export` und `--testmod`. Die Vorlage liegt in `stile/eigener-stil.json`.

## 15. Meilenstein 6: Programmfenster

Start: `Programm\PdaStudio.exe` (braucht die .NET-10-Desktop-Laufzeit). Neu bauen: `dotnet publish src/PdaStudio.App -c Release -r win-x64 --self-contained false -o Programm`.

- **Übersicht:** Map (ZIP oder Ordner) oder Projekt öffnen, auch per Ziehen aufs Fenster; zuletzt bearbeitete Projekte; Spielordner.
- **Analyse:** Ergebnis, Hinweise, erkannte Orte, Fehlliste.
- **Karte:** Vorschau mit Zoom und Verschieben, Stil, Feldnummern, Grundstücksgrenzen, Symbole.
- **Export:** Test-Mod, PDA-Datei, PNG. Vorhandene Dateien werden nur nach Rückfrage ersetzt.
- **Autospeichern:** Jede Änderung geht sofort in `Dokumente\PDA Studio\<Map>.pdaproj` (ZIP mit Einstellungen und Vorschaubild). Die Analyse wird beim Öffnen neu aus der Map gelesen.
- Ziele bei der Original-Map (Map-Ordner oder dessen Elternordner) werden abgelehnt.

## 16. Meilenstein 7: Editor und neues Aussehen

- **Werkzeuge:** Auswählen/Verschieben, Beschriftung, Symbol, Feld (Nummer ändern, ausblenden). Entf löscht, Strg+Z macht rückgängig.
- **Ebenen:** Felder, Straßen, Wege/Höfe, Wasser, Wald, Gebäude, Gelände, Beschriftungen, Symbole, Feldnummern, Grundstücksgrenzen.
- **Farben, Größen, Linien, Schrift:** im Editor; alles Weitere bleibt in der Stil-Datei.
- **Materialien:** auf der Analyse-Seite als Straße, Feldweg, Wasser oder normales Objekt zuordnen; danach wird die Map neu gelesen.
- **Speichern:** Korrekturen liegen getrennt von der Analyse im Projekt (`Edits` in project.json). Ohne Korrekturen ist das Bild pixelgleich zu vorher.
- **Export:** Ebenen und Beschriftungen gelten immer; Symbole und Feldnummern nur mit den Häkchen auf der Export-Seite.
- Namen der Orte werden nicht automatisch ins Bild geschrieben ("Name als Beschriftung einfügen").

## 17. Neue Oberfläche

Eigenes dunkles Design "Flurkarte" nach `DESIGN.md`. Der zweite Modus "Map Creator" ist eingebaut, Verlauf in `MAP_CREATOR_PLAN.md`.

## Offene Punkte

- Bahnstrecken, Brücken, saubere Darstellung gemalter Straßen.
- Gebündelte Modelle.
- Spieltest: Lage im PDA, Feldnummern-Regel und Selbstzeichnen der Nummern.
- Rand und Hof-Buchstaben des Originalbilds.
