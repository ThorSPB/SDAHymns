# The colour of a few screen pixels, frame by frame (only the frames where it changes). One 2x2 crop
# per point, so the video is never held in memory.
import subprocess, sys, numpy as np
video = sys.argv[1]
for spec in sys.argv[2:]:
    x, y = map(int, spec.split(","))
    p = subprocess.run(["ffmpeg", "-v", "error", "-i", video, "-vf", f"crop=2:2:{x}:{y}", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"], capture_output=True)
    px = np.frombuffer(p.stdout, np.uint8).reshape(-1, 2, 2, 3)[:, 0, 0]
    print(f"--- {x},{y}")
    prev = None
    for i, c in enumerate(px):
        c = tuple(int(v) for v in c)
        if prev is None or max(abs(a - b) for a, b in zip(c, prev)) > 2:
            print(f"  {i/60:6.2f} {c}")
            prev = c
