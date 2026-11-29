"""Inline xterm.js + fit addon + css into Web/terminal.html (run after updating vendor files)."""
import pathlib
web = pathlib.Path(__file__).resolve().parent.parent / "src" / "HortonSSH" / "Web"
t = (web / "terminal.template.html").read_text(encoding="utf-8")
v = web / "vendor"
t = t.replace("/*XTERM_CSS*/", (v / "xterm.css").read_text(encoding="utf-8"))
t = t.replace("/*XTERM_JS*/", (v / "xterm.js").read_text(encoding="utf-8"))
t = t.replace("/*FIT_JS*/", (v / "addon-fit.js").read_text(encoding="utf-8"))
t = t.replace("/*SEARCH_JS*/", (v / "addon-search.js").read_text(encoding="utf-8"))
(web / "terminal.html").write_text(t, encoding="utf-8")
print("terminal.html:", len(t), "chars")
