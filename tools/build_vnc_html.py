"""Inline the noVNC bundle into Web/vnc.html (run after updating Web/vendor/novnc.bundle.js).

The bundle is noVNC's core library (MPL-2.0, see Web/vendor/LICENSE-novnc.txt) in one ES module:
  npm i @novnc/novnc@1.7.0 esbuild
  echo "import RFB from '@novnc/novnc'; window.RFB = RFB;" > entry.js
  (patch core/util/browser.js: the H.264 check gets a 1.5 s timeout, see Web/vendor/novnc-patch.txt)
  npx esbuild entry.js --bundle --minify --format=esm --target=es2022 --legal-comments=eof --outfile=novnc.bundle.js
"""
import pathlib
web = pathlib.Path(__file__).resolve().parent.parent / "src" / "HortonSSH" / "Web"
t = (web / "vnc.template.html").read_text(encoding="utf-8")
t = t.replace("/*NOVNC_JS*/", (web / "vendor" / "novnc.bundle.js").read_text(encoding="utf-8"))
(web / "vnc.html").write_text(t, encoding="utf-8")
print("vnc.html:", len(t), "chars")
