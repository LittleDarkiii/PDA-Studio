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
