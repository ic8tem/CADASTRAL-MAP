# Coordinate catastali (Cassini-Soldner)

Molti comuni hanno mappe in un sistema **Cassini-Soldner** locale, con origine propria (spesso un campanile o un vertice trigonometrico). Le coordinate catastali si scrivono **Y = Est, X = Nord**, come in Pregeo.

## Aggancio del comune
Per passare dalle coordinate catastali a quelle geografiche (e viceversa) il programma usa un **aggancio**: una trasformazione calcolata su punti noti. Si ottiene in tre modi:
- dai **CXF** in coordinate catastali caricati;
- dai **punti fiduciali** nella finestra **Cassini-Soldner: punti fiduciali…**, anche con le coordinate della TAF;
- dall'**origine catastale** del comune, se la conosci o la importi da una tabella delle origini.

Un aggancio vale per tutto il comune; se ce n'è uno per un foglio specifico, il programma usa quello.
