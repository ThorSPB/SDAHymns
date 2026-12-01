# The remote's left edge per frame on row y: scanning left from inside the frame until 10 pixels in a
# row are not the panel's neutral dark grey (the wallpaper is light or saturated blue).
import subprocess, sys, numpy as np
video, y, t0, t1 = sys.argv[1], int(sys.argv[2]), float(sys.argv[3]), float(sys.argv[4])
p = subprocess.run(["ffmpeg", "-v", "error", "-ss", str(t0), "-to", str(t1), "-i", video, "-vf", f"crop=960:2:0:{y}", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"], capture_output=True)
rows = np.frombuffer(p.stdout, np.uint8).reshape(-1, 2, 960, 3)[:, 0].astype(int)
out = []
for r in rows:
    panel = (r.max(axis=1) < 75) & ((r[:, 2] - r[:, 0]) < 22)
    run = 0; edge = -1
    for x in range(960):
        run = run + 1 if panel[x] else 0
        if run >= 10:
            edge = x - 9
            break
    out.append(edge + 960)
print([(round(t0 + i / 60, 2), v) for i, v in enumerate(out) if i == 0 or out[i - 1] != v])
