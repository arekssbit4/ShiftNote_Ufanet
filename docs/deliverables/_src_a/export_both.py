import subprocess, sys, os
from pathlib import Path

DELIV = Path(r'D:\ShiftNote\docs\deliverables')
ps1 = Path(__file__).resolve().parent / 'export_pdf.ps1'
for name in sys.argv[1:] or ['Описание предметной области ShiftNote', 'ТЗ_ShiftNote']:
    src = DELIV / (name + '.docx')
    out = DELIV / (name + '.pdf')
    r = subprocess.run(['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(ps1),
                        '-In', str(src), '-Out', str(out)], capture_output=True, text=True, encoding='oem', errors='replace')
    print(name, '->', r.stdout.strip()[-200:], r.stderr.strip()[-200:], r.returncode)
