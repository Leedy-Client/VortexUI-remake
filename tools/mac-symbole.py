"""Baut die Symbolschrift der Mac-Fassung aus Microsofts "Fluent UI System Icons" (MIT-Lizenz).

Der Quelltext benutzt die Zeichenplätze von "Segoe Fluent Icons". Diese Schrift gehört zu Windows und darf nicht mitgeliefert
werden, deshalb legt dieses Skript die offenen Symbole auf dieselben Plätze.

Aufruf: python tools/mac-symbole.py <Ordner fonts aus github.com/microsoft/fluentui-system-icons>   (braucht das Paket fonttools)
"""
import json, re, sys
from pathlib import Path
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont

SYMBOLS = """
E121 clock              E701 wifi_1             E702 bluetooth          E705 shield_keyhole     E706 weather_sunny      E707 location
E708 weather_moon       E70B note               E70D chevron_down       E70E chevron_up         E70F edit               E710 add
E711 dismiss            E712 more_horizontal    E713 settings           E714 video              E715 mail               E716 people
E717 call               E718 pin                E719 shopping_bag       E71B link               E71C filter             E71D apps_list
E71F zoom_out           E720 mic                E721 search             E722 camera             E72A arrow_right        E72B arrow_left
E72C arrow_clockwise    E72D share              E72E lock_closed        E734 star               E735 star:filled        E736 book_open
E737 window             E738 subtract           E739 square             E73A checkbox_checked   E73E checkmark          E740 arrow_maximize
E74A arrow_up           E74B arrow_down         E74C apps               E74D delete             E74F speaker_mute       E753 cloud
E756 window_console     E765 keyboard           E767 speaker_2          E768 play               E769 pause              E76B chevron_left
E76C chevron_right      E76E emoji              E770 laptop             E771 paint_brush        E772 keyboard_mouse     E774 globe
E777 arrow_counterclockwise  E778 call_end      E77A pin_off            E77B person             E783 error_circle       E785 lock_open
E787 calendar_ltr       E790 color              E7A6 arrow_redo         E7A7 arrow_undo         E7B3 eye                E7B5 window_arrow_up
E7BA warning            E7BE hat_graduation     E7C1 flag               E7C2 arrow_move         E7C3 document           E7C4 square_multiple
E7C9 cursor_click       E7E8 power              E7ED alert_off          E7EF window_shield      E7F4 desktop            E7F6 headphones
E7FC games              E80A table              E80F home               E81C history            E81E layer_diagonal     E823 clock
E838 folder_open        E839 network_adapter    E83E battery_charge_9   E83F battery_10         E872 wifi_4             E873 wifi_3
E874 wifi_2             E88E usb_stick          E892 previous           E893 next               E895 arrow_sync         E896 arrow_download
E898 arrow_upload       E8A3 zoom_in            E8A5 document           E8A7 open               E8A9 grid               E8AC rename
E8B1 arrow_shuffle      E8B7 folder             E8B9 image_multiple     E8BB dismiss            E8BD chat               E8BF calendar_today
E8C7 payment            E8C8 copy               E8CE map_drive          E8D2 text_font          E8D4 contact_card       E8D6 music_note_2
E8E1 thumb_like         E8E2 text_align_right   E8E3 text_align_center  E8E4 text_align_left    E8E5 open_folder        E8EC tag
E8EE arrow_repeat_all   E8EF calculator         E8F1 library            E8F2 chat_multiple      E8FC window_apps        E8FD text_bullet_list
E909 earth              E90C panel_left         E90D panel_right        E90E panel_bottom       E90F wrench             E912 window_toolbox
E916 timer              E91B image              E921 subtract           E922 maximize           E93C cd                 E93E live
E943 braces             E945 flash              E946 info               E950 developer_board    E95E heart_pulse        E962 cursor
E968 server_link        E977 desktop_tower      E992 speaker_0          E993 speaker_1          E994 speaker_2          E995 speaker_2
E9A6 zoom_fit           E9CA temperature        E9D2 data_area          E9D9 pulse_square       E9E9 options            EA18 shield
EA3A circle             EA8F alert              EB42 drop:filled        EB51 heart              EB52 heart:filled       EB55 plug_disconnected
EB9F image              EC3B cellular_data_1    EC50 folder             EC54 mic_prohibited     ECA5 glance             ECAA app_generic
ECE9 align_center_vertical   ED1A eye_off       EDA2 hard_drive         F2B7 local_language     F384 globe_prohibited   F3B1 sign_out
"""
# So viel leeren Rand lässt Microsoft je Zeichengröße. Die Windows-Schrift nutzt die ganze Fläche.
SCALE = {20: 1.25, 24: 1.2, 16: 16 / 14, 28: 28 / 24, 32: 32 / 28}
EM = 2048

symbols = {int(code, 16): name for code, name in re.findall(r"([0-9A-F]{4}) (\S+)", SYMBOLS)}
symbols |= {0xE850 + i: f"battery_{i}" for i in range(10)} | {0xE85A + i: f"battery_charge_{i}" for i in range(9)}

root = Path(__file__).resolve().parent.parent
sources = [p for d in ("VortexUI.App", "VortexUI.Mac", "VortexUI.Core") for x in ("*.cs", "*.xaml", "*.axaml") for p in (root / "src" / d).rglob(x) if "obj" not in p.parts]
used = {int(c, 16) for p in sources for c in re.findall(r"(?:\\u|&#x)([EF][0-9A-F]{3})", p.read_text("utf-8-sig"))} - {0xFEFF}
if used - symbols.keys(): sys.exit("Ohne Symbol: " + " ".join(f"{c:X}" for c in sorted(used - symbols.keys())))

fonts = {}
for style in ("Regular", "Filled"):
    font = TTFont(Path(sys.argv[1]) / f"FluentSystemIcons-{style}.ttf")
    names = {}
    for key, code in json.loads((Path(sys.argv[1]) / f"FluentSystemIcons-{style}.json").read_text("utf-8")).items():
        if m := re.fullmatch(r"ic_fluent_(.+)_(\d+)_\w+", key): names.setdefault(m[1], {})[int(m[2])] = code
    fonts[style.lower()] = (font.getGlyphSet(), font.getBestCmap(), names, font["head"].unitsPerEm)

glyphs, missing = {".notdef": TTGlyphPen(None).glyph()}, []
for code, entry in sorted(symbols.items()):
    name, _, style = entry.partition(":")
    glyph_set, cmap, names, em = fonts[style or "regular"]
    size = next((s for s in SCALE if s in names.get(name, {})), None)
    if size is None: missing.append(name); continue
    scale = SCALE[size] * EM / em
    shift = EM / 2 - SCALE[size] * EM / 2
    pen = TTGlyphPen(None)
    glyph_set[cmap[names[name][size]]].draw(TransformPen(pen, (scale, 0, 0, scale, shift, shift)))
    glyphs[f"u{code:X}"] = pen.glyph()
if missing: sys.exit("Unbekannte Namen: " + " ".join(missing))

target = root / "src/VortexUI.Mac/Assets/Mac/Symbole.ttf"
target.parent.mkdir(parents=True, exist_ok=True)
builder = FontBuilder(EM, isTTF=True)
builder.setupGlyphOrder(list(glyphs))
builder.setupCharacterMap({int(g[1:], 16): g for g in glyphs if g != ".notdef"})
builder.setupGlyf(glyphs)
builder.setupHorizontalMetrics({g: (EM, getattr(v, "xMin", 0) or 0) for g, v in glyphs.items()})
builder.setupHorizontalHeader(ascent=EM, descent=0)
builder.setupOS2(sTypoAscender=EM, sTypoDescender=0, sTypoLineGap=0, usWinAscent=EM, usWinDescent=0)
builder.setupNameTable({"familyName": "VortexUI Symbole", "styleName": "Regular", "psName": "VortexUISymbole",
                        "copyright": "Fluent UI System Icons, Copyright (c) 2020 Microsoft Corporation", "licenseDescription": "MIT License"})
builder.setupPost()
builder.font["head"].created = builder.font["head"].modified = 3881260800  # Fester Zeitpunkt, damit gleiche Quellen dieselbe Datei ergeben.
builder.font.recalcTimestamp = False
builder.save(target)
print(f"{len(glyphs) - 1} Symbole, {target.stat().st_size} Bytes")
