# PDA Studio – Konzept "Map Creator"

Zweiter Arbeitsmodus: neue Kartenlandschaften erzeugen, bearbeiten und als PDA ausgeben.
Modus A ("Vorhandene Map") bleibt unverändert und erfindet weiterhin nichts.

## 1. Aufbau

```
Einstellungen + Seed ─► Generator ─► WorldPlan (Vektordaten, echte Meter) ─► MapModel ─► Renderer / Stile / Export
                                         ▲                                              (wie bisher)
                                      Editor
```

- **Neues Projekt `PdaStudio.Generator`.** Es hängt nur von `PdaStudio.Core` ab.
- **`WorldPlan` ist die Wahrheit:** Höhenraster, Flussläufe mit Breite, Seen und Wälder als Polygone, Straßen als
  Linienzüge mit Klasse, Brücken, Felder, Orte, Gebäude. Alles in Metern, Ursprung in der Kartenmitte (wie in LS25).
  Damit kann später eine spielbare Map daraus entstehen.
- **`WorldPlan → MapModel`:** Der vorhandene Renderer, die Stile, Symbole, Beschriftungen und der PNG/DDS-Export
  funktionieren dann auch für erzeugte Karten. Neu dazu kommt nur die Darstellung von Brücken.
- **Projektdatei:** speichert den fertigen Plan, nicht nur den Seed. So bleibt eine Karte erhalten, auch wenn der
  Generator später verbessert wird. Seed, Einstellungen und Generator-Version stehen mit drin.

## 2. Reihenfolge der Erzeugung

Jede Stufe baut auf der vorigen auf, deshalb passt alles zusammen.

1. **Gelände:** Höhen aus Rauschen mit Landschaftsprofil (Flachland, Hügel, Berge, Alpen, Nord-/Süddeutschland, Skandinavien).
2. **Gewässer:** Flüsse folgen dem Gefälle von Rand zu Rand oder in einen See; Nebenarme münden in den Hauptfluss;
   Seen füllen Senken. Ein Fluss, der im Nichts endet, ist dadurch ausgeschlossen.
3. **Orte:** Dörfer dort, wo es flach, trocken und gut gelegen ist.
4. **Hauptstraßen:** verbinden Dörfer und Kartenränder; die Wegsuche bestraft Steigung und Wasser. Wo sie Wasser
   queren, entsteht eine Brücke.
5. **Landstraßen und Feldwege, Dorfstraßen, Bauplätze.**
6. **Höfe, Verkaufsstellen, Produktionen** an erreichbaren Straßen.
7. **Felder:** Die Flächen zwischen Straßen, Wasser und Wald werden in Parzellen geteilt, ausgerichtet an der Straße.
   Jedes Feld grenzt an eine Straße oder einen Feldweg.
8. **Wälder:** zusammenhängend auf steilen, feuchten und übrigen Flächen, mit Waldwegen.

**Seeds:** Jede Stufe und jeder Bereich bekommt eigene Zufallszahlen aus dem Karten-Seed. So lässt sich ein
Ausschnitt neu würfeln, ohne den Rest zu verändern.

## 3. Automatische Prüfungen (als Tests, über viele Seeds)

- Jeder Fluss endet am Rand, in einem See oder in einem Fluss.
- Jedes Dorf, jeder Hof und jede Produktion ist über Straßen erreichbar.
- Jede Querung von Straße und Wasser hat eine Brücke.
- Kein Feld überlappt Wasser, Straße, Wald oder ein anderes Feld; jedes Feld ist angebunden.
- Derselbe Seed mit denselben Einstellungen ergibt dieselbe Karte.

## 4. Oberfläche

- Start mit zwei Wegen: **Vorhandene Map** oder **Neue Karte erzeugen**.
- Einstellungen: Größe (2, 4, 8 km oder eigene), Landschaft, Straßennetz, Gewässer, Landwirtschaft, Seed.
- **Vergleich:** mehrere Seeds als kleine Vorschauen nebeneinander, die beste wird übernommen.
- Editor: dieselbe Arbeitsfläche, zusätzlich Straßen und Flüsse zeichnen, Flächen anlegen/löschen,
  Bereich markieren und nur diesen neu erzeugen.

## 5. Meilensteine

| # | Inhalt | Ergebnis |
|---|---|---|
| G1 | `WorldPlan`, Gelände, Gewässer, Höhenmodell-Export (`dem.png`), Geländeprüfungen | erste Bilder und eine Höhendatei für den GIANTS Editor |
| G2 | Orte, Straßennetz, Brücken | verbundene Landschaft |
| G3 | Felder, Wälder, Höfe, Standorte, Prüfungen | vollständige Karte |
| G4 | Oberfläche: Einstellungen, Seeds, Vergleich, Speichern | im Programm benutzbar |
| G5 | Bearbeiten: zeichnen, löschen, Bereich neu erzeugen | Karteneditor |
| G6 | weitere Geodaten für eine spielbare Map (Texturgewichte, Straßen-Splines, Feldgrenzen) | eigener späterer Schritt |

## 6. Grenzen

- Ohne vorhandene Map gibt es keinen Test-Mod: Ausgabe sind Projektdatei, PNG, DDS und das Höhenmodell.
- Die erzeugte Karte ist ein Entwurf. Eine spielbare Map braucht Gelände, Texturen und Objekte im GIANTS Editor (G6).

## 7. Algorithmen und Datenstrukturen

| Aufgabe | Verfahren | Warum |
|---|---|---|
| Zufall | eigener Generator (xoshiro256**), Unter-Seeds je Stufe und Kachel | gleicher Seed = gleiche Karte, auch auf anderem Rechner |
| Grundform | Simplex-Rauschen in mehreren Stärken, leicht verzerrt (Domain Warping) | natürliche Formen statt gleichmäßiger Buckel |
| Täler und Abfluss | hydraulische Erosion auf grobem Raster, danach Senken füllen (Priority-Flood) | Täler passen zu den Flüssen, keine Löcher |
| Flüsse | Fließrichtung und Einzugsgebiet je Zelle; Fluss = Zellen mit viel Einzugsgebiet, geglättet mit Mäandern | laufen immer bergab, Nebenarme münden von selbst |
| Seen | gefüllte Senken ab Mindestgröße | ebener Wasserspiegel |
| Dorfplätze | Eignungskarte (Neigung, Wassernähe, Hochwasser, Lage), Poisson-Verteilung | Abstand zwischen Orten, sinnvolle Lage |
| Hauptstraßen | Verbindungsnetz (Delaunay, Mindestspannbaum plus einige Ringe), Wegsuche A* mit Kosten für Steigung, Wasser, Kurven | Orte sicher verbunden, Straßen folgen dem Gelände |
| Organisches Netz | vorhandene Straßen werden günstiger: neue Wege bündeln sich | wirkt gewachsen |
| Dorfstraßen | Verzweigen entlang der Durchgangsstraße mit Abstands- und Kreuzungsregeln | nachvollziehbare Struktur |
| Felder | Restflächen als Polygone, rekursiv quer zur Straße teilen; Größen und Unregelmäßigkeit je Profil | jedes Feld hat Zufahrt, Formen passen zur Region |
| Wälder | Eignung (steil, feucht, abgelegen) plus Rauschen, zusammenhängende Flächen, Mindestgröße | keine Baumkrümel |
| Brücken | Schnitt Straße × Wasser, rechtwinklig ausgerichtet | stehen genau dort, wo sie gebraucht werden |

**Datenstrukturen**
- `HeightField`: Zahlenraster (float), Rechenraster 2–4 m, Ausgabe 1 m.
- `FlowField`: Fließrichtung und Einzugsgebiet je Zelle.
- `RoadGraph`: Knoten (Kreuzungen) und Kanten (Linienzug, Klasse, Breite, Brücken); damit prüft man Erreichbarkeit.
- `Region`: Polygon mit Art (Feld, Wald, See, Ortsfläche) und Herkunft-Seed.
- Räumlicher Index (Gitter-Hash) für schnelle Abfragen "was liegt hier?".
- Jedes Element hat eine feste ID und das Merkmal **von Hand geändert**: Neu erzeugen lässt Handarbeit stehen.

## 8. Gelände, das Sinn ergibt

Feste Grenzen je Landschaft (Vorschlagswerte, werden an Bildern und im Editor nachgestellt):

| Landschaft | Höhenunterschied auf 2 km |
|---|---|
| Norddeutschland / Flachland | 5–20 m |
| Süddeutschland / Hügel | 30–90 m |
| Skandinavien | 30–110 m |
| Bergland | 80–180 m |
| Alpen | 120–230 m |

| Worauf | höchste Neigung |
|---|---|
| Dorf, Hof, Produktion | 3 % (Fläche wird eingeebnet) |
| Feld | 10 % (Ziel: unter 6 %) |
| Hauptstraße / Feldweg | 8 % / 12 % |
| freies Gelände | 60 %, steiler nur nie |

- Unter Straßen wird das Gelände längs geglättet und **quer waagerecht** gemacht, mit weichen Böschungen. So liegt nichts schief.
- Unter Höfen und Gebäuden entsteht eine ebene Fläche mit weichem Übergang.
- Flussbetten werden eingeschnitten; Ufer liegen überall über dem Wasser.
- Automatische Prüfungen nach jedem Erzeugen und Bearbeiten: keine Spitzen oder Löcher (Sprung je Meter),
  Neigungsgrenzen eingehalten, Flüsse nie bergauf, Höhen im darstellbaren Bereich. Fehler werden auf der Karte markiert.

## 9. Höhenmodell für den GIANTS Editor

Geprüft an allen acht installierten Maps: `dem.png`, **16 Bit Graustufen**, Kantenlänge **Meter + 1**
(2 km → 2049, 4 km → 4097), `unitsPerPixel="1"`, `heightScale="255"`. Höhe in Metern = Wert / 65535 × heightScale.

- Export schreibt genau dieses Format, dazu eine kurze Textdatei mit heightScale, unitsPerPixel und Größe.
- Verwendung: in der Kopie einer passend großen Map bzw. Vorlage die `data/dem.png` ersetzen.
  Ob der Editor sie so fehlerfrei lädt, wird in G1 mit deinem GIANTS Editor ausprobiert.
- Mit heightScale 255 sind höchstens 255 m Höhenunterschied möglich; die Alpen werden entsprechend gestaucht.
- Für spielbare Maps sind 2, 4 und 8 km sinnvoll; freie Größen gelten nur für den PDA-Entwurf.
- Objekte, Texturen und Fruchtflächen der Vorlage passen nicht zum neuen Gelände; das ist G6.
- Offen für G6: wie sich Flüsse mit Gefälle im Spiel als Wasserfläche umsetzen lassen.

## 10. Leistung, Speichern, Bearbeiten, Modul

- **Leistung (Ziele, noch nicht gemessen):** 2 km Vorschau unter 10 s, 8 km unter 60 s. Grob rechnen, fein ausgeben,
  Stufen parallel wo möglich, Fortschrittsanzeige je Stufe, abbrechbar. Änderungen rechnen nur betroffene Kacheln neu.
- **Speichern:** `.pdaproj` (ZIP) mit Einstellungen, Seed, Generator-Version, `plan.json` (Vektoren) und Höhen als
  16-Bit-Raster; automatisches Speichern wie bisher.
- **Nachbearbeiten:** jede Änderung ist rückgängig machbar; Gelände passt sich geänderten Straßen und Höfen an.
- **Eigenes Modul:** `PdaStudio.Generator` (ohne Oberfläche, voll testbar); in der App ein eigener Bereich.

## Stand G1 (23.12.2026)

Fertig: Modul `PdaStudio.Generator` mit Gelände, Flüssen, Bächen, Seen, Höhenmodell-Export und Geländeprüfungen.
Noch nicht im Programmfenster; bedient wird es über die Kommandozeile:

```powershell
dotnet run -c Release --project src/PdaStudio.Cli -- neu --seed 1 --groesse 2048 --landschaft Huegel --gewaesser Flusssystem --out output/neu
```

- Landschaften: Flachland, Norddeutschland, Huegel, Sueddeutschland, Skandinavien, Bergland, Alpen
- Gewässer: Keine, EinSee, Seen, Fluss, Flusssystem, FluesseUndSeen
- Ergebnis je Karte: `karte.png`, `dem.png`, `hinweise.txt`, `plan.json`
- Beispiele: Ordner `docs/g1`

Gemessen: 2 km etwa 1–2 s, 8 km etwa 6 s. 48 Tests bestanden, davon alle Landschaften × Gewässerarten × 3 Seeds (1-km-Karten).

Abweichungen vom Plan:
- Mulden bleiben im Gelände. Auffüllen oder Öffnen mit Gräben erzeugte Platten und gerade Linien.
- Die Höhenunterschiede sind kleiner als die Richtwerte, wo die Hänge sonst zu steil würden (z. B. Alpen Seed 3: 122 m).

Offen:
- Editor-Test: Der Nutzer hat bestätigt, dass das Gelände im GIANTS Editor gut aussieht.
- An einzelnen Stellen sind im Relief feine gerade Knicke sichtbar.
- Die Prüfungen finden Steilwände, Wasser bergauf und Flüsse ohne Ende, aber nicht, ob eine Landschaft gut aussieht.

## Stand G2 (23.12.2026)

Fertig: Dörfer mit Namen, Hauptstraßen zwischen den Dörfern und aus der Karte, Dorfstraßen, Feldwege, Brücken, Häuser.
Das Gelände wird unter Dörfern und Straßen eingeebnet und steckt so in `dem.png`. `plan.json` enthält Wege, Brücken und Gebäude mit Koordinaten.
Beispiele: Ordner `docs/g2`, Aufruf wie bei G1.

Gemessen: 2 km etwa 2 s, 4 km 6 s, 8 km 12 s. 49 Tests bestanden. Geprüft werden unter anderem: Straßennetz zusammenhängend und bis zum Kartenrand,
jedes Dorf angeschlossen, Straßen nicht zu steil und quer eben, kein Wegstück ohne Brücke im Wasser, kein Haus auf der Straße.

Offen:
- In den Bergen schneiden Hauptstraßen teils tief in den Hang ein.
- Häuser sind Platzhalter (Rechtecke mit Satteldach), keine Spielobjekte.
- Die Zahl der Dörfer hängt nur von der Kartengröße ab; einstellbar wird sie in der Oberfläche (G4).
- Editor-Test: Der Nutzer hat bestätigt, dass Straßen und Dorfflächen im GIANTS Editor sauber aussehen.

## Stand G3 (23.12.2026)

Fertig: Höfe, Getreidehandel, Tankstelle, Landmaschinenhändler, Molkerei, Sägewerk, Bäckerei, nummerierte Felder, Wälder, Zufahrtswege zu den Feldern.
Höfe und Betriebe bekommen eine eingeebnete Fläche in `dem.png`; `plan.json` enthält Felder, Betriebe und Bäume.
Neue Option: `--landwirtschaft wenig|normal|viel`. Beispiele: Ordner `docs/g3`.

49 Tests bestanden. Zusätzlich geprüft: Felder überlappen nicht, liegen nicht in Wasser oder auf Straßen, sind nicht zu steil und haben einen Weg;
es gibt mindestens einen Hof; Hofflächen sind eben.

Offen:
- 8-km-Karten brauchen deutlich länger als 2-km-Karten (rund eine Minute oder mehr).
- Gebäude sind Platzhalter, Felder und Wälder stehen nicht als Spielobjekte in der Karte (G6).
- Feldränder sind stellenweise noch zackig.
- Die G3-Höhendatei ist noch nicht im GIANTS Editor ausprobiert.

## Grenze für Felder

Das Spiel und der GIANTS Editor kennen höchstens 254 Farmlands. Auch Wälder sind Farmlands: Felder und Wälder zusammen sind deshalb höchstens 250;
wo es mehr wären, werden die Felder größer. Als eigenes Farmland zählt ein Wald ab 1 ha, höchstens die 90 größten; kleinere gehören zum Land daneben.
Für G6 gilt: Höfe und übriges Land brauchen ebenfalls Farmlands, dafür bleiben nur 4 frei oder sie gehören zu einem Feld daneben.

## Stand G4 (23.12.2026)

Fertig: Im Programm gibt es die Seite „Neue Karte“: Seed (eingeben oder würfeln), Größe (2, 4, 8 km), Landschaft, Gewässer, Landwirtschaft, Aussehen;
Vorschau mit Vergrößern und Verschieben; Karten merken, wieder öffnen, nebeneinander vergleichen, entfernen; Export (`karte.png`, `dem.png`, `hinweise.txt`, `plan.json`)
in einen neuen Ordner. Gemerkt werden die Einstellungen unter `Dokumente\PDA Studio\Karten`.

Prüfung: 50 Tests bestanden; `PdaStudio.exe --generator <Ordner>` spielt die Seite durch und legt Bilder ab.

Abweichungen und offen:
- Keine freie Kartengröße (der GIANTS Editor braucht 2, 4 oder 8 km).
- Straßennetz und Dörfer sind noch nicht einstellbar.
- Ein laufendes Erzeugen lässt sich nicht abbrechen.
- Die Karte lässt sich noch nicht bearbeiten (G5).

## Stand G4b: Orte und weitere Einstellungen (23.12.2026)

Neu: Ortsart (nur Dörfer / Kleinstadt und Dörfer / Stadt und Dörfer), Anzahl der Orte und der Höfe, Waldmenge.
Städte haben ein Straßenraster, dichte Häuserzeilen, Gewerbehallen am Rand, Marktplatz, Rathaus, Schule und Kirche; Dörfer haben mehr Seitenstraßen, Scheunen und eine Kirche.
Kommandozeile: `--orte doerfer|kleinstadt|stadt --anzahl N --hoefe N --wald wenig|normal|viel`. 53 Tests bestanden.

Offen: Das Stadtraster wirkt sehr gleichmäßig; Gebäude bleiben Platzhalter.

## Größere Plätze (23.12.2026)

Nach dem Test im GIANTS Editor waren die Plätze zu klein für echte Gebäude. Jetzt (Stufe „Groß“): Hof etwa 130–160 × 100–120 m, Getreidehandel 110 × 80,
Molkerei, Sägewerk und Händler 90 × 68, Tankstelle 56 × 40, Bäckerei 46 × 36. Einstellbar: Kompakt / Groß / Sehr groß (`--plaetze kompakt|gross|sehrgross`).
Der Export enthält zusätzlich `bauplan.png` (4096 px, ohne Symbole, Nummern und Namen) als Unterlage für den Editor. 53 Tests bestanden.

## Gewachsene Orte (23.12.2026)

Rückmeldung: Die Stadt sah „reingeschmissen“ aus. Das Straßenraster ist entfallen. Städte wachsen jetzt wie Dörfer: krumme Gassen zweigen von der Durchgangsstraße ab,
weitere von diesen Gassen. Häuser innen dicht und höher, außen lockerer mit Gärten und Bäumen; kein freier Wiesenring mehr, Felder reichen an den Ort heran.
Städte weichen Flüssen eher aus. Höfe: Gebäude um einen befestigten Hof, Zufahrt, Baumreihen. Zufahrtswege meiden Seeufer. 53 Tests bestanden.

## Felder und Straßennetz (23.12.2026)

Feldgrenzen: Teilungsschnitte schräg und geschwungen, Ecken gerundet, lange Kanten leicht gebogen (an Wegen bleibt die Kante am Weg).
Städte: Querstraßen verbinden die Gassen, damit keine Schleifen wie Einbahnstraßen übrig bleiben. 53 Tests bestanden.

## Umgebung als I3D (23.12.2026)

Der Export enthält `hintergrund.i3d` + `hintergrund.png` (Backdrop.cs): Gelände-Ring (mindestens 1 km breit), an die Randhöhen angeschlossen, mit Schürze gegen Spalten,
weiterlaufenden Flüssen und Hauptstraßen (aufgemalt) und einfachen Bäumen. Ohne Kollision. Aufbau nach dem GIANTS-I3D-Exporter. 54 Tests bestanden.
Noch offen: Import im GIANTS Editor durch den User prüfen.

## Straßennetz-Auswahl (23.12.2026)

Sparsam / Normal / Dicht, Kommandozeile `--strassen`. Normal ergibt dieselben Karten wie vorher.
Dicht fügt Ausfahrten nach allen Seiten, Querverbindungen durchs offene Land und mehr Feldwege hinzu.
Damit ist der Punkt "Straßennetz nicht einstellbar" aus G4 erledigt. Weitere Schritte stehen in `ENTWICKLUNGSPLAN.md`.
