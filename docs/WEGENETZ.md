# Wegenetz: Regeln und Prüfung (Version 1.0.6)

## Was der Generator macht
1. Dörfer setzen, dann Landstraßen zwischen ihnen und aus der Karte hinaus, Dorfstraßen, Feldwege (wie bisher).
2. Neu: Zufahrten vom nächsten Weg auf jeden Hof und Betrieb (4 m breit; vom Feldweg aus als Feldweg).
3. Neu: Waldwege zu jedem Wald ab 2 ha. Die Felder werden danach um diese Wege herum eingeteilt.
4. Neu: Feldzufahrten setzen an der Mitte des Wegs an, nicht mehr daneben.
5. Neu: Nachbearbeitung (`WayTidy`): Lücken schließen, Inseln anschließen, sinnlose Enden kürzen, doppelte Wege entfernen.

## Was die Prüfung findet (`WayChecks`, Seite „Qualität“)
Weg ohne Verbindung, Ende im Nirgendwo, Lücke kurz vor einem Weg, doppelte Strecke, scharfer Knick, Selbstkreuzung,
Hof/Feld/Wald/Dorf ohne Weg. Wo es eine eindeutige Korrektur gibt, steht ein Knopf dabei; „Ablehnen“ blendet den Fund
dauerhaft aus. Übernommene Vorschläge sind normale Straßenänderungen und lassen sich rückgängig machen.

## Grenzen
- Sinnvolles Ziel heißt: Kartenrand, Hof/Betrieb, Haus, bei Neben- und Feldwegen auch Feld, bei Feldwegen auch Wald.
- Fußwege werden nicht erzeugt. Waldwege und Schotterwege sind Feldwege, es gibt keine eigenen Wegtypen dafür.
- Gespeicherte Karten behalten ihr altes Netz; die Prüfung bietet dort Korrekturen an.
- Vorhandene Maps (Modus „Bestehende Map“) werden nicht geprüft.
- Vereinzelt bleiben Funde: enge Kurven, und ein Weg zu einem Feld, das nach dem Geländeformen als zu steil wegfällt.
