"""Create the SKY·C lettermark and multi-resolution Windows icon with Pillow."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

target = Path(__file__).parent / "WpfApp1" / "Assets"
target.mkdir(parents=True, exist_ok=True)
image = Image.new("RGBA", (1024, 1024))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((24, 24, 1000, 1000), radius=244, fill="#113D35")
draw.rounded_rectangle((76, 76, 948, 948), radius=196, outline="#529B82", width=8)
font = ImageFont.truetype("C:/Windows/Fonts/arialbd.ttf", 248)
text = "SKY·C"
box = draw.textbbox((0, 0), text, font=font)
draw.text(((1024-box[2]+box[0])/2, (1024-box[3]-box[1])/2), text, font=font, fill="#DAFFE9")
draw.rounded_rectangle((384, 730, 640, 750), radius=10, fill="#9EE7BE")
image.save(target / "SkyCamera.png")
image.save(target / "SkyCamera.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
