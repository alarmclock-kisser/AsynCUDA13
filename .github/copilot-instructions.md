# Copilot Instructions

## General Guidelines
- Bei laufender Codearbeit keine Ankündigungen ohne anschließende unmittelbare Ausführung erfolgen.

## Projektrichtlinien
- Das Projekt AsynCUDA13.Runtime soll CUDA 13 nutzen oder OpenCL, je nach Config; Für Kompatiblität auch zu älterer Hardware, CUDA-12 (kunzmi's ManagedCuda-12 + CuFFT in 12.x + NVRTC in 12.x) nugets mit einbauen bitte. Wwenn CUDA konfiguriert, zuerst schauen, welche CUDA Version auf dem System installiert ist, demnach die jeweiligen Nugets nutzen. .

## Media-Objekte
- Media-Objekte müssen `Id` und `CreatedAt` ausschließlich bei ihrer eigenen Initialisierung unveränderlich setzen. Clone-, Copy- und CreateFromInfo-Pfade dürfen diese Werte niemals übernehmen.

## Tests
- Tests sollen MSTest mit Shouldly, AAA-Struktur, parametrierten DataRow-Tests und aussagekräftigen Mengen-/Prädikatsassertionen verwenden.
- OpenCL-Servicekomponenten sollen jeweils in separaten, feingranularen Testklassen getestet werden; Memory-, Compiler- und Execute-Tests sollen DataRows sowie positive und negative Fälle mit Assertions auf Exceptions und Fehlermeldungen enthalten.