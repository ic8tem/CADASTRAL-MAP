"""Verifica con ezdxf i DXF con la posizione geografica scritti dal collaudo (solo sul ramo di prova)."""
import glob
import sys

import ezdxf

cartella = sys.argv[1]
file = sorted(glob.glob(f"{cartella}/geodata_*.dxf"))
errori = 0
if not file:
    print("nessun file geodata_*.dxf")
    sys.exit(1)
for f in file:
    doc = ezdxf.readfile(f)
    audit = doc.audit()
    geo = doc.modelspace().get_geodata()
    problemi = [str(e.message) for e in audit.errors]
    if geo is None:
        problemi.append("GEODATA non collegato al Model_Space")
    else:
        try:
            epsg, _ = geo.get_crs()
        except Exception as ex:  # noqa: BLE001
            epsg = None
            problemi.append(f"sistema non letto: {ex}")
        if epsg not in (25832, 25833, 25834):
            problemi.append(f"EPSG inatteso: {epsg}")
    stato = "OK  " if not problemi else "FAIL"
    print(f"  {stato} {f.split('/')[-1]} versione={doc.dxfversion} correzioni={len(audit.fixes)} {'; '.join(problemi)}")
    errori += bool(problemi)
sys.exit(1 if errori else 0)
