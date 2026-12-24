# Plan: Optionale I3D-Modellgenerierung

Stand 24.12.2026. Phase 1 ist programmiert (Version 1.0.4); die Sichtprüfung der beiden Teststücke im GIANTS Editor ist bestanden.

## 1. Was die Referenzdateien zeigen

Geprüft an der LS25-Installation (nur gelesen).

| Befund | Fundstelle | Folge für uns |
|---|---|---|
| Format ist i3D Version 1.6 | `data/maps/mapEU/mapEU.i3d` | Unser Hintergrund-Export schreibt bereits 1.6, der Schreiber wird wiederverwendet |
| Straßen nutzen `roads_mat` / `sideRoads_mat` mit `vertexPaintShader.xml`, Variante `alphaNoise_terrainFormat` | mapEU, Materialien 305 und 328 | Materialien 1:1 so übernehmen, Texturen nur als `$data/...` verweisen (nichts kopieren) |
| Feldwege: `dirtRoad01_mat`, Variante `alphaNoise_terrainFormat_customParallax` | mapEU, Material 82 | ebenso |
| Straßendetails liegen als Decal (`decalLayer`, ohne Schatten) | Gruppen `roads`, `dirtRoadsIntersections`, `roadSigns` | Straßenteile als Decal auf dem Gelände |
| Fertige Modelle für Schilder, Laternen, Masten, Brücken, Bildstöcke | `data/maps/*/textures/props`, `.../buildings`, `data/placeables` | Nicht nachbauen, sondern darauf verweisen |
| Geometrie der Spieldateien liegt in `.i3d.shapes` | überall | Wir schreiben die offene XML-Form (`IndexedTriangleSet`), wie beim Hintergrund |

**Noch offen (wird in Phase 1 geklärt):**

- Welche Vertex-Daten der Straßen-Shader braucht (z. B. Vertexfarben). Dazu wird ein echtes Straßen-Mesh aus den `.shapes` ausgelesen.
- Ob der GIANTS Editor unsere Datei mit diesem Shader richtig anzeigt. Das muss im Editor angesehen werden.
- Kollision und Kollisionsmasken für Brücken: aus den Brückenmodellen des Spiels ablesen.
- Aufbau eines Verweises auf ein anderes i3d im Szenenbaum: aus mapEU ablesen.

**In Phase 1 abgelesen:** Straßen-Meshes haben Normalen, UV, Vertexfarbe und Tangenten; Seitenstraße und Feldweg sind 4 m breit, die Textur wiederholt sich alle 16 m. Materialien werden beim Export aus der installierten mapEU gelesen. Attribute laut offiziellem Schema i3d-1.6.xsd.

**Phase 2 (Version 1.0.5):** Straßennetz als `strassennetz_asphalt.i3d` und `strassennetz_feldwege.i3d`, Kacheln von 256 m, Höhe aus dem Höhenmodell. Rang an Kreuzungen: Kreisverkehr, Hauptstraße, Straße, Feldweg; die nachrangige endet an der Kante. Gleichartige Stücke, die ohne Knick über 65° aneinanderstoßen, werden verbunden. Unter Brücken liegt kein Belag (Brücken folgen in Phase 3). Auf vorhandenen Maps werden nur selbst eingezeichnete Straßen erzeugt; an deren Modellen wird nichts zugeschnitten. Sichtprüfung im GIANTS Editor steht aus.

**Version 1.0.7:** Jede Kreuzung ist eine eigene zusammenhängende Fläche mit ausgerundeten Ecken (Rasterfelder von 4 m um Stellen, an denen sich Wege nahekommen, fein aufgeteilt in 1 m). Der Texturrand folgt dem Umriss und läuft nicht mehr quer über Einmündungen; kurze Überstände werden abgeschnitten. Feldwege enden an der Asphaltkante und weiten sich in sie hinein.

**Phase 3 (Version 1.0.8):** `bruecken.i3d` und `bordsteine.i3d`, nur zusammen mit dem Straßennetz.

- Brücke: Betonkörper (0,6 m dick) mit 0,9 m hohen Brüstungen, Pfeiler etwa alle 22 m, Fahrbahn mit dem Straßen- oder Feldwegmaterial. Die Fahrbahn schließt an beiden Enden auf der Höhe des Höhenmodells an.
- Bordsteine: 15 cm breit, 12 cm hoch, entlang des Asphaltrands innerhalb der Orte, auch um die ausgerundeten Kreuzungsecken. An Hofzufahrten und Feldwegen bleibt der Rand offen.
- Kollision: `static`, Gruppe `0x601c`, Maske `0xfffffbff`, wie die befahrbaren Straßen der mapEU. Material: `concreteGenericEroded_mat` der mapEU.
- Die Fahrbahn auf der Brücke hat keine eigene Kollision; gefahren wird auf dem Betonkörper 2 cm darunter.
- Sichtprüfung und Befahren im GIANTS Editor bzw. Spiel stehen aus.

**Version 1.0.9 (nach der ersten Sichtprüfung):**

- Brückenfahrbahn liegt überall mindestens 8 cm über dem Gelände (vorher schien an den Ufern Gras durch) und reicht 30 cm unter die Brüstungen.
- Bordsteine folgen dem Umriss als durchgehende, geglättete Linien, 25 cm breit, über den ausgefransten Rand der Straßentextur.
- Wege, die am Ende zurücklaufen, werden bereinigt; kleine Zacken in Feldwegen geglättet; zwei Stücke, die allein aneinanderstoßen, werden auch bei scharfem Bogen verbunden.

**Version 1.0.10:** An Feldweg-Kreuzungen laufen die Fahrspuren des durchgehenden Wegs gerade durch (ein zweiter Streifen 1 cm über der Kreuzungsfläche; ob das im Editor flimmert, ist noch zu prüfen). Ein einmündender Weg zählt jenseits der Mitte des anderen nicht mehr mit, damit an der Gegenkante keine Beule entsteht.

**Version 1.0.11 (nach Rückmeldung aus dem GIANTS Editor):**

- Straßen und Feldwege sind eine ebene Fläche auf Höhe 0 ohne Überlappungen; das Anlegen ans Gelände macht der Nutzer im Editor. Nur die Brücken haben Höhen.
- Bordsteine sind auf Wunsch wieder entfernt.
- Fahrspuren kreuzen sich in einer Lage (der zweite Weg liegt in der spurlosen Mitte des ersten); der zusätzliche Streifen aus 1.0.10 ist entfallen.
- Feldweg-Enden, die wenige Meter aneinander vorbeigehen, werden auf einen Punkt gezogen (Ursache der S-Beulen).

## 2. Woher die Formen kommen

- **Generierte Maps:** Straßen, Wege, Kreuzungen, Kreisverkehre, Brücken und Gelände sind exakt bekannt.
- **Vorhandene Maps:** Die Straßen gibt es dort schon als Modelle. Modelle entstehen nur für Straßen, die du selbst im Planungswerkzeug eingezeichnet hast. Erfunden wird nichts.

**Eigene Texturen:** Im Stil-Bereich kann je eine eigene Textur für Straßen und Feldwege gewählt werden (bereits eingebaut, wirkt im Kartenbild). Die I3D-Straßen bekommen in Phase 1 dieselbe Textur mit derselben Kachelgröße. Dafür wird die Originaldatei mit exportiert, weil im Projekt nur eine kleine Kopie liegt.

## 3. Was erzeugt wird und was verwiesen wird

| Kategorie | Weg |
|---|---|
| Straßen, Feldwege, Kreuzungen, Kreisverkehre | eigene Modelle mit Spielmaterialien |
| Markierungen, Bordsteine | Markierungen aus der Straßentextur, Bordsteine als eigenes schmales Modell |
| Brücken | eigenes Modell (Länge passt genau), mit Kollision |
| Schilder, Wegweiser, Laternen, Leitpfosten | Verweis auf Modelle des Spiels, von uns platziert |
| Felsen, Vegetation, Deko | Verweis auf Modelle des Spiels |
| Zäune | im Spiel sind das Platzierobjekte; erst prüfen, ob ein Verweis sinnvoll ist |

## 4. Bedienung

- Schalter **„3D-Assets generieren (GIANTS I3D)“** je Projekt, **standardmäßig aus**. Ausgeschaltet ändert sich nichts.
- Eingeschaltet: Kategorien zum Ankreuzen, Exportordner, Vorschau, Export einzeln oder gesamt.
- Nur fertige Kategorien werden angezeigt. Keine Häkchen ohne Funktion.
- Der Hintergrund-Export bleibt davon unabhängig.
- Vorhandene Dateien werden nie ohne Rückfrage überschrieben. Original-Maps werden nicht verändert.

## 5. Phasen

| Phase | Inhalt | Fertig, wenn |
|---|---|---|
| 1 | Schalter, Exportordner, Überschreibschutz; **ein** Stück Asphaltstraße und **ein** Stück Feldweg mit Kurve | du beide im GIANTS Editor geöffnet hast und sie richtig aussehen |
| 2 | Ganzes Straßen- und Wegenetz mit Kreuzungen und Kreisverkehren, in Kacheln aufgeteilt | Netz liegt in GE passend auf dem Höhenmodell |
| 3 | Brücken mit Kollision, Bordsteine | man in GE bzw. im Spiel darüberfahren kann |
| 4 | Schilder, Laternen, Leitpfosten, Felsen, Vegetation als Verweise | Verweise laden ohne Fehler im Editor-Log |
| 5 | Vorschau im Programm, Einzelexport, Wiederverwendung erzeugter Teile | Tests und Programmprüfung fehlerfrei |

Phase 1 ist bewusst klein: Erst wenn Material und Aufbau im Editor stimmen, lohnt sich das ganze Netz.

## 6. Grenzen

- Kreuzungen werden schlichter als von Hand modellierte.
- Ohne Sichtprüfung im GIANTS Editor gilt kein Modelltyp als fertig.

## Version 1.0.12: Phase 4 (Objekte als Verweise)

Bäume, Straßenlaternen und Bildstöcke werden wie in der mapEU als `ReferenceNode` auf Modelle des Spiels geschrieben; es wird nichts kopiert.

- `baeume.i3d`: die Baumpunkte des Kartenplans, gemischt aus Eiche, Buche und Espe; keine auf Straßen.
- `laternen.i3d`: `lightPole02`, in den Orten alle 30 m, abwechselnd links und rechts.
- `bildstoecke.i3d`: `crossroadsShrine`, wo außerorts ein Feldweg abzweigt, mindestens 450 m voneinander.

Alle stehen auf der Höhe des Höhenmodells.

Nicht umgesetzt, weil kein passendes einzelnes Modell gefunden wurde:
- Schilder: `roadSigns.i3d` (mapEU) enthält viele Schilder in einer Datei; ein Verweis würde alle auf einmal setzen. Die einzelnen `trafficSigns*.i3d` gehören zur asiatischen Karte.
- Leitpfosten: im Spielordner kein Modell gefunden.
- Felsen: nur zerstörbare Missionsfelsen gefunden.

## Version 1.0.13

Der 3D-Export schreibt in einen Unterordner des gewählten Ordners, benannt nach der Projektdatei.

## Version 1.0.14: Phase 5

- **Vorschau:** Draufsicht aus denselben Formen und Plätzen, aus denen die Dateien entstehen, mit Menge je Kategorie (nur Straßennetz, nicht die Teststücke).
- **Einzelexport:** je Kategorie in der Vorschau.
- **Wiederverwendung:** Eine Datei, die schon genau diesen Inhalt hat, bleibt stehen. Gefragt wird nur bei Dateien, die sich ändern würden. Die Modelle von Bäumen, Laternen und Bildstöcken sind ohnehin Verweise auf das Spiel.
