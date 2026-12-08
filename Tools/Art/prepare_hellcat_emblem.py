"""Render the clean Hellcat vector mark for a smoothly tinted dashboard icon.

Source: https://iconape.com/srt-dodge-demon-and-hellcat-logo-logo-icon-svg-png.html
The right-hand Hellcat path is retained; the composite's background and other marks are excluded.
"""
import sys
from pathlib import Path
import xml.etree.ElementTree as ET

sys.path[:0] = [str(Path(__file__).parent / "vendor"), str(Path(__file__).parent.parent / "Audio/vendor")]
from svgpathtools import parse_path
import resvg_py

root = ET.parse("Temp/RedlineLogo/emblem.svg").getroot()
paths = root.findall(".//{http://www.w3.org/2000/svg}path")
path_data = paths[3].attrib["d"]
left, right, top, bottom = parse_path(path_data).bbox()
padding = max(right - left, bottom - top) * .045
svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="{} {} {} {}"><path fill="#fff" fill-rule="nonzero" d="{}"/></svg>'.format(
    left - padding, top - padding, right - left + padding * 2, bottom - top + padding * 2, path_data)
Path("Tools/Art/HellcatEmblem.svg").write_text(svg, encoding="utf-8")
png = resvg_py.svg_to_bytes(svg_string=svg, width=1024, shape_rendering="geometric_precision")
Path("Assets/Redline/Resources/HellcatEmblem.png").write_bytes(png)
print("Rendered clean transparent Hellcat vector at 1024px.")
