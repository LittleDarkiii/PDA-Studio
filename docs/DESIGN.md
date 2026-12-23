# PDA Studio: Designsystem "Flurkarte"

Leitidee: ein Zeichentisch bei Nacht. Graphit, die Grüntöne der Felder und das Türkis von Vermessungsgeräten.
Erkennungszeichen: vier Ackerflächen (Programmsymbol, Logo, Ladezeichen) und ein Flurstück-Mosaik auf dem Dashboard.

## Farben (`Theme/Tokens.xaml`)

| Name | Wert | Einsatz |
|---|---|---|
| Bg0 | #0E1110 | Fensterrahmen, Arbeitsfläche |
| Bg1 | #121615 | Seiten, Navigation |
| Surface1 | #171C1A | Karten, Panels |
| Surface2 | #1F2523 | Eingaben, Knöpfe |
| Surface3 | #2A3230 | Hover |
| Line | #232A28 | Trennungen (sparsam) |
| Text / Muted / Faint | #ECF2EF / #98A6A1 / #66736F | Haupttext, Nebentext, Beschriftungen |
| Accent | #3DD6A8 | Hauptaktion, Auswahl (Schrift darauf: #06231A) |
| Moss / Sand / Water / Clay | #9CCB6B / #E3B968 / #5CB4D6 / #E07A62 | Erfolg, Hinweis, Wasser, Fehler |

## Schrift

Segoe UI Variable (Text und Titel), Bahnschrift (Kartenbezug), Cascadia Mono (Seed, Werte).

## Bausteine

- Stile in `Theme/Controls.xaml`, Symbole in `Theme/Icons.xaml`, gezeichnete Bilder der Auswahlkarten in `Art.cs`.
- Auswahl mit Bild: `Tiles` (ListBox). Kurze Zahlenauswahl: `Chips`.
- Neue Seiten und Funktionen verwenden diese Bausteine, keine eigenen Farben.

## Bewegung

Hover 120 bis 200 ms, Seitenwechsel 240 ms, Seitenleiste 180 ms, Meldungen 4 s. Abschaltbar in den Einstellungen.

## Navigation

Seitenleiste mit Gruppen: Dashboard, Projekte, Bestehende Map, PDA-Editor, Export, Map Creator, unten Einstellungen.
Unter 1280 px Breite sowie im Editor und Map Creator klappt sie auf Symbole ein.
Editor: Werkzeuge und Zoom schweben über der Karte, rechts ein Panel (Auswahl, Ebenen, Stil) mit ziehbarer Breite.

## Meldungen

Eigene Dialoge. Fehler sagen, was passiert ist und was man tun kann. Erfolge erscheinen kurz unten rechts.
