"""アプリのアイコン (src/LadderTemplates.App/App.ico) を作る。使い方: python3 tools/make_icon.py (Pillow が必要)

絵柄はラダー図の母線、接点、コイル。小さい大きさでは線がつぶれるので、接点を1つだけにした別の絵にする。
"""
import io, pathlib, struct
from PIL import Image, ImageDraw

BLUE, WHITE, AMBER = "#0B5CAD", "#FFFFFF", "#FFC83D"
K = 8  # 大きく描いてから縮める


# 小さい絵の寸法 (画素): 母線の太さ、接点の左端、接点の上端
SMALL = {16: (1, 5, 4), 20: (2, 7, 5), 24: (2, 9, 6)}


def draw(size):
    s = K if size in SMALL else size * K / 32
    im = Image.new("RGBA", (size * K, size * K))
    d = ImageDraw.Draw(im)

    def box(x, y, w, h, color):
        d.rectangle([round(x * s), round(y * s), round((x + w) * s) - 1, round((y + h) * s) - 1], fill=color)

    d.rounded_rectangle([0, 0, size * K - 1, size * K - 1], radius=round(size * K * 0.17), fill=BLUE)
    if size in SMALL:
        rail, contact, top = SMALL[size]
        middle = size // 2 - 1
        for mirror in (False, True):  # 左右対称
            def put(x, y, w, h, color):
                box(size - x - w if mirror else x, y, w, h, color)
            put(2, 2, rail, size - 4, WHITE)                                    # 母線
            put(2 + rail, middle, contact - 2 - rail, 2, WHITE)                 # 横線
            put(contact, top, 2, size - top * 2, AMBER)                         # 接点
    else:
        box(4, 5, 2, 22, WHITE), box(26, 5, 2, 22, WHITE)
        box(6, 10, 4, 2, WHITE), box(14, 10, 4, 2, WHITE), box(24, 10, 2, 2, WHITE)
        box(9, 7, 2, 8, AMBER), box(13, 7, 2, 8, AMBER)
        d.ellipse([round(17 * s), round(7 * s), round(25 * s) - 1, round(15 * s) - 1], outline=WHITE, width=round(2 * s))  # コイル
        box(6, 21, 4, 2, WHITE), box(14, 21, 12, 2, WHITE)
        box(9, 18, 2, 8, WHITE), box(13, 18, 2, 8, WHITE)
    return im.resize((size, size), Image.BOX)


def main():
    sizes = [16, 20, 24, 32, 40, 48, 64, 256]
    data = []
    for size in sizes:
        b = io.BytesIO()
        draw(size).save(b, "PNG")
        data.append(b.getvalue())
    out, at = struct.pack("<HHH", 0, 1, len(sizes)), 6 + 16 * len(sizes)
    for size, png in zip(sizes, data):
        out += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(png), at)
        at += len(png)
    path = pathlib.Path(__file__).parent.parent / "src/LadderTemplates.App/App.ico"
    path.write_bytes(out + b"".join(data))


if __name__ == "__main__":
    main()
