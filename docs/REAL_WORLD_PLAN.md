# Plan: Real World Import

Stand: 24.12.2026. Noch nichts davon ist programmiert.

## 1. Was es im Programm schon gibt

| Vorhanden | Nutzen für den Import |
|---|---|
| `WorldPlan` (Map Creator): Höhen, Straßen, Gewässer, Häuser, Felder, Wälder, in echten Metern | Ziel der Übernahme. Danach funktionieren Kartenbild, PDA, Versionen, 3D-Export wie bisher. |
| Gelände-Ansicht (Schattierung, Höhen, Steigung, Täler) | Anzeige des echten Höhenmodells |
| Straßen-Editor (verschieben, Breite, löschen) | Bearbeiten importierter Straßen |
| `dem.png`-Export, I3D-Straßen, Brücken, Bäume | Weg in den GIANTS Editor |
| Qualitätsprüfung, Projektdateien | Grundlage für Importprüfung und Speicherung |

## 2. Lücken, die ehrlich geschlossen werden müssen

- **Häuser** sind heute Rechtecke. Echte Gebäudeumrisse brauchen ein Vieleck.
- **Bearbeiten** geht heute für Straßen, Felder, Orte und Beschriftungen, nicht für Gebäude, Gewässer und Wälder.
- **Wegarten:** Es gibt nur Hauptstraße, Straße, Feldweg. Fußweg, Waldweg, Hofzufahrt brauchen eigene Arten.
- **Höhen:** Das Spiel speichert 0 bis `heightScale` (üblich 255 m). Echte Orte liegen höher. Gespeichert wird deshalb „Höhe minus Versatz“; der Versatz steht im Projekt. Bei mehr als 255 m Höhenunterschied braucht die Map einen größeren `heightScale` (im Editor zu prüfen).
- **Kartengröße:** Das Höhenmodell für den Editor braucht 2048, 4096 oder 8192 m. Ein freier Ausschnitt bekommt die nächstgrößere Geländegröße, der Rest wird mit echten Daten der Umgebung gefüllt. Nie gestreckt.
- **Felder und Wälder:** höchstens 250 zusammen. Echte Gegenden haben oft mehr Flurstücke; dann wählt oder verbindet der Nutzer.
- **3D-Vorschau, Abbrechen, Kachelspeicher** gibt es noch nicht.

## 3. Datenquellen

| Zweck | Quelle | Bedingungen |
|---|---|---|
| Hintergrundkarte | tile.openstreetmap.org | Nur anzeigen, was gerade angesehen wird. Kein Vorab-Laden, keine Offline-Nutzung, eigener User-Agent, Quellenangabe. [Richtlinie](https://operations.osmfoundation.org/policies/tiles/) |
| Ortssuche | Nominatim | Höchstens 1 Anfrage je Sekunde für das ganze Programm, keine Vorschläge beim Tippen, Ergebnisse zwischenspeichern, eigener User-Agent, Quellenangabe. [Richtlinie](https://operations.osmfoundation.org/policies/nominatim/) |
| Straßen, Gebäude, Gewässer, Flächen | OpenStreetMap über Overpass API | Faire Nutzung, bei Ablehnung warten. Der öffentliche Server ist zeitweise überlastet (am 24.12.2026 selbst gesehen: „at capacity“). [Info](https://wiki.openstreetmap.org/wiki/Overpass_API) |
| Ersatz | Eigene `.osm`-Datei laden (z. B. Geofabrik-Auszug) | ohne Server |
| Höhen weltweit | Copernicus DEM GLO-30, [AWS Open Data](https://registry.opendata.aws/copernicus-dem/) | frei mit Quellenvermerk; Stand der Daten älter; einzelne Länder fehlen |
| Höhen genau | DGM1/DGM5 der Bundesländer (z. B. [Bayern](https://geodaten.bayern.de/opengeodata/OpenDataDetail.html?pn=dgm1), CC BY 4.0) | Lizenz, Format und Kachelung je Land verschieden; je Land einzeln prüfen und einbauen |

Wichtig:
- Copernicus ist ein **Oberflächenmodell**: Wälder und Häuser sind als Buckel enthalten, und 30 m Raster zeigt keine Gräben oder Böschungen. Für glaubwürdiges Gelände ist DGM1 nötig. Das Programm zeigt Quelle und Auflösung immer an.
- OpenStreetMap steht unter [ODbL](https://www.openstreetmap.org/copyright): Wer die Karte weitergibt, muss „© OpenStreetMap-Mitwirkende“ nennen. Das Programm erzeugt dafür einen Quellentext.
- Google Maps: nur Koordinaten einfügen. Es werden keine Daten von dort gelesen.

## 4. Aufbau

```
PdaStudio.Geo   (neu, ohne Oberfläche)
  Laden         Nominatim, Overpass, Höhenkacheln; Begrenzung, Abbruch, Zwischenspeicher
  Projektion    Länge/Breite -> Meter um den Kartenmittelpunkt (X Ost, Z Süd)
  Ebenen        Rohdaten als Objekte mit Eigenschaften und OSM-Nummer
  Höhen         GeoTIFF lesen, in Kacheln auf der Platte halten
  Prüfung       Lücken, kaputte oder doppelte Objekte, außerhalb des Ausschnitts
  Übernahme     Ebenen -> WorldPlan (je Kategorie wählbar)
PdaStudio.App   neue Seite „Real World“ mit Kartenansicht und Ebenenliste
```

Speicherung neben dem Projekt in `<Name>.geo/`: heruntergeladene Rohdaten, Höhenkacheln und **getrennt davon** deine Änderungen. Eine Ebene neu zu laden ersetzt nur die Rohdaten. Trifft eine Änderung ein Objekt, das es nicht mehr gibt, wird gefragt.

## 5. Phasen (jede mit deiner Freigabe)

| Phase | Inhalt | Fertig, wenn |
|---|---|---|
| R1 | Seite „Real World“: Kartenansicht, Ortssuche, Koordinaten, Klick, Ausschnitt 2/4/8 km oder frei, Maße | du dein Dorf findest und der Rahmen stimmt |
| R2 | OSM-Ebenen laden, ein-/ausblenden, Objekt anklicken, Zwischenspeicher, Abbrechen, `.osm`-Datei | Straßen und Gebäude deines Dorfes stimmen |
| R3 | Höhenmodell (Copernicus): Werte, Schattierung, Höhenlinien, Profil, `dem.png` | das Gelände im GIANTS Editor zur Karte passt |
| R4 | DGM1: Datei laden, dann automatisch für dein Bundesland | genaue Höhen mit Quellenangabe |
| R5 | Übernahme in den Map Creator, je Kategorie | Karte entsteht und Straßen sind bearbeitbar |
| R6 | Gebäude, Gewässer, Wälder bearbeiten | verschieben, ändern, löschen |
| R7 | Importprüfung, einzelne Ebenen aktualisieren | Probleme werden gezeigt, Änderungen bleiben |
| R8 | 3D-Vorschau, Export für GE, Quellentext, Setup | Tests und Programmprüfung fehlerfrei |

Jede Phase wird mit echten Daten getestet. Wenn eine Quelle nicht antwortet, sagt das Programm das und meldet keinen Erfolg.

## Version 1.1.0: R1 gebaut

Seite „Real World“, Projekt `PdaStudio.Geo` (Koordinaten, Projektion, Kachel- und Suchdienst). Die Auswahl steht in `realworld.json`, der Zwischenspeicher in `Geodaten/`, beides im Ordner „PDA Studio“. Noch werden keine Kartendaten übernommen.
Prüfung mit echten Diensten: `PdaStudio.exe --realworld <Ordner>`.

## Version 1.2.0: R2 gebaut

Daten über Overpass in drei Abfragen (Verkehr, Gebäude, Natur), gespeichert in `Geodaten/OSM/<Mitte_Größe>/`. Bei Auslastung zwei neue Versuche. Eine unvollständige Antwort wird nicht behalten. Alternativ `.osm`-Datei (XML, kein `.pbf`). Ebenen ein/aus, Klick zeigt Name, Maße und OSM-Merkmale. Waldweg = Feldweg, dessen Mitte in einem Wald liegt. Geprüft an 2 × 2 km bei Tomerdingen (243 Objekte); 8 × 8 km ist noch nicht geprüft.

## Version 1.3.0: R3 gebaut

Copernicus GLO-30 kachelweise per HTTP-Bereich (kein Konto, keine neue Bibliothek), gespeichert in `Geodaten/Hoehen/`. Raster 1025 x 1025 über dem Ausschnitt, dazwischen kubisch geglättet. Geländebild wie auf der Seite "Gelände", Höhenlinien, höchste und tiefste Stelle, Höhenprofil, Export `dem.png` + `hinweise.txt` (Versatz; heightScale 255, größer nur wenn nötig, im GIANTS Editor noch nicht geprüft). Teststadt: Kröpelin (Mecklenburg-Vorpommern) - damit ist auch das Land für das DGM1 in R4 klar.

## Version 1.4.0: R4 gebaut

DGM1 Mecklenburg-Vorpommern automatisch: 2-km-GeoTIFF-Kacheln (`dgm1_33_<Ost>_<Nord>_2_gtiff.tif`, 16 MB, UTM33, 32 Bit, unkomprimiert) vom Downloaddienst der Landesvermessung (ATOM_MV_DGM), Lizenz CC BY 4.0, Nennung "© GeoBasis-DE/M-V (Jahr)". Andere Länder: eigene GeoTIFF-Dateien (UTM) öffnen; XYZ wird noch nicht gelesen. Geländemodell mit 1 m bis 4 km Kantenlänge, darüber gröber. Kacheln in `Geodaten/Hoehen/DGM1`, berechnetes Modell in `Geodaten/Hoehen/Karten/*.dgm`. Geprüft: Kröpelin 2 x 2 km (4 Kacheln, 33-92 m).

## Version 1.5.0: R5 gebaut

`RealWorldImport` (Generator) macht aus OSM-Daten und Höhenmodell denselben Plan wie der Map Creator; "Als Projekt übernehmen" öffnet ihn im Editor. Wählbar: Straßen, Feld-/Waldwege, Fußwege, Gebäude, Gewässer, Äcker, Wiesen, Wälder. Höhen = 5 m + Höhe über der tiefsten Stelle, ab 244 m Unterschied gestaucht. Grenze 250 Felder und Wälder. Gebäude als Rechtecke; Löcher in Feldern werden nicht ausgespart; keine Höfe/Verkaufsstellen. Geprüft: Kröpelin (301 Wegstücke, 1803 Gebäude, 14 Felder, 2 Wälder, 12 Seen; 3D-Export läuft). Offen: GIANTS Editor; die Wegenetz-Prüfung meldet echte Sackgassen als Warnung.

**Test im GIANTS Editor 10.0.14 (25.12.2026, Kröpelin, Kopie einer 2-km-Map):** `dem.png` mit heightScale 255 an 10 Punkten ohne messbare Abweichung. Bäume, Bildstöcke und die 861 Laternen stehen auf dem Gelände. Die Straßen liegen wie festgelegt flach auf Höhe 0 und damit unter dem Gelände; ihr Verlauf passt von oben zur Karte (Sichtprüfung). Brücken nur rechnerisch geprüft. Nicht im Spiel gefahren.

## Version 1.6.0: R6 gebaut

Neues Werkzeug im PDA-Editor (nur erzeugte Karten): Gebäude verschieben, Länge, Breite, Höhe und Drehung ändern, löschen; Seen und Teiche verschieben, vergrößern, verkleinern, löschen (Bett wird aufgefüllt bzw. neu ausgehoben); Wasserläufe verschieben, Breite, löschen; Wälder verschieben, Größe, löschen (die Bäume darin gehen mit). Die Änderungen stehen im Projekt (`MapEdits.Areas`), die Kartendatei bleibt unverändert (`AreaDesigner`). Grenzen: nichts Neues hinzufügen, keine Umrisse einzelner Punkte ziehen; das alte Bett eines verschobenen Wasserlaufs bleibt im Gelände erzeugter Karten.

Außerdem behoben (seit R5): Bei echten Orten standen Laternen nur 120 m um die Ortsmitte. Jetzt stehen sie dort, wo Häuser höchstens 40 m entfernt sind (Kröpelin: 696 statt 24).

## Version 1.7.0: R7 gebaut

**Importprüfung** (Seite Real World, nach dem Laden): unbrauchbare Objekte, doppelte Gebäude und Wege, Lücken bis 4 m im Straßennetz, Gebäude mit der Mitte auf der Straße (Korrektur aus, weil es Durchfahrten gibt) und Objekte außerhalb des Ausschnitts. „Zeigen“ springt von Fall zu Fall. Korrekturen wirken beim Übernehmen auf eine Kopie, die geladenen Daten bleiben (`ImportCheck`).

**Aktualisieren**: Ist ein Projekt desselben Ausschnitts offen, lassen sich Straßen, Gebäude, Gewässer (mit Gelände), Felder und Wälder einzeln durch neu geladene Daten ersetzen. Es entsteht immer eine Kopie „… aktualisiert“. Änderungen wandern zu dem Objekt, das an derselben Stelle steht; was nicht mehr passt, wird vorher genannt. Geänderte Straßen ohne Gegenstück bleiben als eigene Straßen (`PlanUpdate`). Grenzen: Neue Höhen kommen nur zusammen mit „Gewässer (mit Gelände)“; die Versionen des alten Projekts bleiben beim alten Projekt.

## Version 1.8.0: R8 gebaut

**3D-Ansicht** (Export und Gelände, nur erzeugte Karten und echte Orte): Gelände aus dem Höhenmodell mit dem Kartenbild, Häuser als Blöcke mit Satteldach, Bäume als Kegel; drehen, verschieben, zoomen, Höhen bis 5-fach überzeichnen (`Preview3D`, ohne neue Bibliothek). Reine Ansicht.

**Quellentext:** bei echten Orten auf der Export-Seite (mit "Text kopieren") und als `PDAStudio_quellen.txt` neben PNG, DDS, Blueprint, Kartendaten und 3D-Assets. `hinweise.txt` nennt jetzt den Weg zu den 3D-Assets.

**Export für den GIANTS Editor:** unverändert `dem.png`, Hintergrund, Plan und I3D-Dateien. Kröpelin: 696 Laternen, 424 Bäume und 6 Bildstöcke rechnerisch gegen die exportierte `dem.png` geprüft (höchstens 2 mm Abweichung). Nach R8 nicht erneut im GIANTS Editor geöffnet. Häuser werden nicht als 3D-Objekte exportiert.
