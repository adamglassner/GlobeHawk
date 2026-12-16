"""Builds GlobeHawk's icon fonts from Microsoft's Fluent UI System Icons (MIT) and writes the matching C# constants.

Each icon gets a private-use code point; the app refers to icons by name through the Ic class (Models/Ic.cs),
e.g. Text="{x:Static m:Ic.Home}" in XAML or Ic.Home in code.

    python tools/make_icon_font.py <path to fluentui-system-icons/fonts>

Output: src/GlobeHawk.Desktop/Assets/Fonts/GlobeHawkIcons-{Regular,Filled}.ttf and src/GlobeHawk.Desktop/Models/Ic.cs
"""
import json, sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._c_m_a_p import cmap_format_4

# C# name -> Fluent icon name. Code points are assigned in this order from U+E000, so only ever append.
ICONS = [
    ('Home', 'home'),
    ('Globe', 'globe'),
    ('Earth', 'earth'),
    ('Map', 'map'),
    ('MapDrive', 'map_drive'),
    ('Location', 'location'),
    ('MyLocation', 'my_location'),
    ('LocationLive', 'location_live'),
    ('Navigation', 'navigation'),
    ('Directions', 'directions'),
    ('Route', 'arrow_routing'),
    ('Car', 'vehicle_car'),
    ('Bus', 'vehicle_bus'),
    ('Train', 'vehicle_subway'),
    ('Bicycle', 'vehicle_bicycle'),
    ('Walk', 'person_walking'),
    ('Airplane', 'airplane'),
    ('Truck', 'vehicle_truck'),
    ('Parking', 'vehicle_car_parking'),
    ('StreetView', 'person_standing'),
    ('StreetSign', 'street_sign'),
    ('Building', 'building'),
    ('Buildings', 'building_multiple'),
    ('Shop', 'building_retail'),
    ('Food', 'food'),
    ('Coffee', 'drink_coffee'),
    ('Bed', 'bed'),
    ('GasPump', 'gas_pump'),
    ('Cart', 'cart'),
    ('ShoppingBag', 'shopping_bag'),
    ('Beach', 'beach'),
    ('Water', 'water'),
    ('Tree', 'tree_deciduous'),
    ('Mountain', 'mountain_location_bottom'),
    ('Tent', 'tent'),
    ('Ticket', 'ticket_diagonal'),
    ('Weather', 'weather_partly_cloudy_day'),
    ('Snow', 'weather_snowflake'),
    ('Temperature', 'temperature'),
    ('Bookmark', 'bookmark'),
    ('Star', 'star'),
    ('Heart', 'heart'),
    ('Flag', 'flag'),
    ('Pin', 'pin'),
    ('Tag', 'tag'),
    ('Tour', 'slide_play'),
    ('Ruler', 'ruler'),
    ('Draw', 'draw_shape'),
    ('Shapes', 'shape_union'),
    ('Pen', 'pen'),
    ('Layers', 'layer_diagonal'),
    ('Layer', 'layer'),
    ('Cube', 'cube'),
    ('Camera', 'camera'),
    ('Images', 'image_multiple'),
    ('Video', 'video'),
    ('Play', 'play'),
    ('Pause', 'pause'),
    ('History', 'history'),
    ('Timeline', 'timeline'),
    ('Clock', 'clock'),
    ('GlobeClock', 'globe_clock'),
    ('Calendar', 'calendar_ltr'),
    ('CalendarStar', 'calendar_star'),
    ('Offline', 'cloud_arrow_down'),
    ('Cloud', 'cloud'),
    ('Sync', 'arrow_sync'),
    ('Share', 'share'),
    ('Print', 'print'),
    ('Export', 'arrow_export'),
    ('Import', 'arrow_import'),
    ('Download', 'arrow_download'),
    ('Document', 'document'),
    ('Folder', 'folder'),
    ('FolderOpen', 'folder_open'),
    ('List', 'list'),
    ('Add', 'add'),
    ('Check', 'checkmark'),
    ('Dismiss', 'dismiss'),
    ('Info', 'info'),
    ('Warning', 'warning'),
    ('Search', 'search'),
    ('Settings', 'settings'),
    ('Sun', 'weather_sunny'),
    ('Moon', 'weather_moon'),
    ('Save', 'save'),
    ('Copy', 'copy'),
    ('More', 'more_horizontal'),
    ('ChevronUp', 'chevron_up'),
    ('ChevronDown', 'chevron_down'),
    ('ChevronLeft', 'chevron_left'),
    ('ChevronRight', 'chevron_right'),
    ('ZoomIn', 'zoom_in'),
    ('ZoomOut', 'zoom_out'),
    ('Options', 'options'),
    ('Sort', 'arrow_sort'),
    ('Filter', 'photo_filter'),
    ('Apps', 'apps'),
    ('Lightbulb', 'lightbulb'),
    ('Hand', 'hand_left'),
    ('Grid', 'grid'),
    ('Eye', 'eye'),
    ('Rotate', 'arrow_rotate_clockwise'),
    ('RotateLeft', 'arrow_rotate_counterclockwise'),
    ('Reset', 'arrow_reset'),
    ('Maximize', 'arrow_maximize'),
    ('FullScreen', 'full_screen_maximize'),
    ('Compass', 'compass_northwest'),
    ('Sparkle', 'sparkle'),
    ('People', 'people'),
    ('Person', 'person'),
    ('Phone', 'phone'),
    ('Speed', 'top_speed'),
    ('Trending', 'arrow_trending'),
    ('Bot', 'bot_sparkle'),
    ('Lock', 'lock_closed'),
    ('Text', 'text_t'),
    ('Up', 'arrow_up'),
    ('Down', 'arrow_down'),
    ('Left', 'arrow_left'),
    ('Right', 'arrow_right'),
    ('Surface', 'globe_surface'),
    ('GlobeLocation', 'globe_location'),
    ('ArrowTurnLeft', 'arrow_turn_up_left'),
    ('ArrowTurnRight', 'arrow_turn_right'),
    ('ArrowUturn', 'arrow_hook_up_left'),
    ('ArrowRepeat', 'arrow_repeat_all'),
    ('ArrowUp', 'arrow_up'),
    ('Swap', 'arrow_swap'),
    ('Delete', 'delete'),
    ('Undo', 'arrow_undo'),
    ('Mountain2', 'data_area'),
    ('Briefcase', 'briefcase'),
]
CP = {name: 0xE000 + i for i, (name, _) in enumerate(ICONS)}


def build(src_dir, style, family, out_dir):
    names = json.load(open(f'{src_dir}/FluentSystemIcons-{style}.json'))
    font = TTFont(f'{src_dir}/FluentSystemIcons-{style}.ttf')
    cmap = font.getBestCmap()
    chosen = {}
    for name, fluent in ICONS:
        for size in (20, 24, 16, 28):
            key = f'ic_fluent_{fluent}_{size}_{style.lower()}'
            if key in names:
                chosen[CP[name]] = cmap[names[key]]
                break
        else:
            sys.exit(f'missing icon: {fluent} ({style})')
    opts = subset.Options()
    opts.glyph_names = True
    opts.notdef_outline = True
    opts.name_IDs = ['*']
    opts.layout_features = []
    sub = subset.Subsetter(opts)
    sub.populate(glyphs=sorted(set(chosen.values())))
    sub.subset(font)
    table = cmap_format_4(4)
    table.platformID, table.platEncID, table.language = 3, 1, 0
    table.cmap = chosen
    font['cmap'].tables = [table]
    for rec in font['name'].names:
        if rec.nameID in (1, 4, 16):
            rec.string = family
        elif rec.nameID == 6:
            rec.string = family.replace(' ', '')
        elif rec.nameID in (2, 17):
            rec.string = 'Regular'
    out = f'{out_dir}/GlobeHawkIcons-{style}.ttf'
    font.save(out)
    print(out, len(chosen), 'icons')


def write_constants(path):
    lines = [
        '// Generated by tools/make_icon_font.py. Do not edit by hand; add icons there and re-run it.',
        'namespace GlobeHawk.Models;',
        '',
        '/// <summary>Icon glyphs in the GlobeHawk icon fonts (Fluent UI System Icons). XAML: {x:Static m:Ic.Home}.</summary>',
        'public static class Ic',
        '{',
    ]
    for name, fluent in ICONS:
        lines.append(f'    public const string {name} = "\\u{CP[name]:04X}"; // {fluent}')
    lines.append('}')
    open(path, 'w', newline='\n').write('\n'.join(lines) + '\n')
    print(path)


if __name__ == '__main__':
    src = sys.argv[1]
    out = 'src/GlobeHawk.Desktop/Assets/Fonts'
    build(src, 'Regular', 'GlobeHawk Icons', out)
    build(src, 'Filled', 'GlobeHawk Icons Filled', out)
    write_constants('src/GlobeHawk.Desktop/Models/Ic.cs')
