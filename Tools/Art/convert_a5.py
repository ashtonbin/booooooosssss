"""Convert the user's GIF to a Unity atlas, retaining transparency and frame timing."""
from pathlib import Path
import math
from PIL import Image

source = Path.home() / 'Downloads/A-5_Animation.gif'
target = Path(__file__).resolve().parents[2] / 'Assets/Redline/Resources'
gif = Image.open(source)
columns = math.ceil(math.sqrt(gif.n_frames))
cell = 256
atlas = Image.new('RGBA', (columns * cell, columns * cell))
durations = []
for index in range(gif.n_frames):
    gif.seek(index)
    frame = gif.convert('RGBA')
    frame.thumbnail((cell - 4, cell - 4), Image.Resampling.LANCZOS)
    x, y = (index % columns) * cell, (index // columns) * cell
    atlas.paste(frame, (x + (cell - frame.width)//2, y + (cell - frame.height)//2))
    durations.append(str(gif.info.get('duration', 100) / 1000))
atlas.save(target / 'A5EntityAtlas.png', optimize=True)
(target / 'A5EntityTiming.txt').write_text('\n'.join(durations), encoding='utf-8')
print(f'{gif.n_frames} frames; {sum(map(float, durations)):.2f}s; {atlas.size}')
