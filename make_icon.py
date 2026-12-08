"""Regenerate icon.ico — little NPC face: dark rounded square, green visor eyes."""
from PIL import Image, ImageDraw

S = 256
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

BG = (10, 14, 10, 255)      # #0a0e0a
PANEL = (16, 21, 16, 255)
BORDER = (29, 43, 29, 255)
GREEN = (0, 230, 118, 255)  # #00e676
DIM = (111, 143, 118, 255)

# rounded head
m = 22
d.rounded_rectangle([m, m + 18, S - m, S - m - 14], radius=34, fill=BG, outline=GREEN, width=8)
# antenna
d.line([S // 2, m + 18, S // 2, m - 8], fill=GREEN, width=8)
d.ellipse([S // 2 - 9, m - 18, S // 2 + 9, m], fill=GREEN)
# visor eyes
ey = 108
d.rounded_rectangle([58, ey, 108, ey + 30], radius=14, fill=GREEN)
d.rounded_rectangle([S - 108, ey, S - 58, ey + 30], radius=14, fill=GREEN)
# mouth — flat, faintly unimpressed, very NPC
d.line([88, 186, S - 88, 186], fill=DIM, width=8)
# side ears
d.rounded_rectangle([m - 8, 96, m + 4, 150], radius=6, fill=BORDER)
d.rounded_rectangle([S - m - 4, 96, S - m + 8, 150], radius=6, fill=BORDER)

img.save("icon.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
img.resize((128, 128)).save("icon.png")
print("wrote icon.ico / icon.png")
