# Blueprint-Datei (`*.blueprint.json`), Version 1

Ein eigenes, offenes Format von PDA Studio mit den Planungsdaten einer Karte. **Es ist kein LS25- oder GIANTS-Format**
und wird von Spiel und GIANTS Editor nicht gelesen. Es dient zum Weiterverarbeiten, Vergleichen und Archivieren.

UTF-8, JSON. Alle Koordinaten in Metern, Ursprung in der Kartenmitte, erster Wert = x (nach Osten), zweiter = z (nach Süden).

| Schlüssel | Inhalt |
|---|---|
| `format`, `version` | `"pdastudio-blueprint"`, `1`. Bei Änderungen am Aufbau wird `version` erhöht. |
| `name`, `groesse` | Name und Kantenlänge in Metern |
| `koordinaten` | Beschreibung des Koordinatensystems |
| `generator` | Seed und Einstellungen, nur bei erzeugten Karten; sonst `null` |
| `felder` | `id`, `nummer`, `mitte`, `quadratmeter`, `umriss` (Punktliste), `herkunft` |
| `waelder`, `seen`, `gebaeude` | wie `felder`, ohne Nummer. Nur bei erzeugten Karten. Umrisse von Wäldern und Seen folgen dem Raster (Treppenform), Löcher fehlen. |
| `strassen` | `id`, `art` (`MainRoad`, `Street`, `Track`), `breite`, `punkte`, `hoehen`, `herkunft` |
| `gewaesser` | wie `strassen` mit `art` `River`/`Brook`; `breiten` und `hoehen` (Wasserspiegel) je Punkt |
| `standorte` | `id`, `name`, `art` (z. B. `Farm`, `SellPoint`), `position`, `herkunft` |
| `orte` | Dörfer und Städte, nur bei erzeugten Karten |
| `beschriftungen` | eigene Texte |
| `unbekannt` | Klartext: was für diese Karte nicht ermittelt werden konnte |

`herkunft`: `map` (aus den Dateien der Map gelesen), `generator` (erzeugt), `hand` (selbst geändert oder ergänzt).

Eine leere Liste bei einer vorhandenen Map heißt nicht „gibt es nicht“: Siehe `unbekannt`. Die Höhen der Karte stehen nicht
in dieser Datei, sondern im Höhenmodell (`dem.png`).
