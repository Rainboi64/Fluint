"""Shortens the paths in the comments of a script that emcc has made: "// include: /somewhere/file.js" becomes "// include: file.js".

    python3 forget.py <script>
"""
import pathlib, re, sys

script = pathlib.Path(sys.argv[1])
text = script.read_text()
shorter = re.sub(r"^(// (?:end )?include: ).*[/\\\\]", r"\1", text, flags=re.MULTILINE)
if shorter != text:
    script.write_text(shorter)
