"""Convert one clothing-only GLB into the three armor models for its assigned set."""
from pathlib import Path
import sys

SETS = {
    'totk_starter': ('1043', 'S'),
    'totk_climb': ('014', 'L'),
    'totk_cold': ('009', 'C'),
    'totk_mid': ('001', 'M'),
    'totk_hot': ('008', 'H'),
    'totk_wet': ('006', 'W'),
}


def outfit_actors(number):
    return {
        'Head': 'Armor_1151_Head' if number == '1043' else f'Armor_{number}_Head',
        'Upper': f'Armor_{number}_Upper',
        'Lower': f'Armor_{number}_Lower',
    }


def outfit_models(source, main, code):
    import build_avatar as avatar

    _, _, meta = avatar.open_model('Link.Link_RaulSkin')
    hero = avatar.skeleton(meta)
    outfit_head = avatar.origins[avatar.joint_names.index('Head')].copy()
    headwear = avatar.visible_part('headwear')
    hats = avatar.wardrobe_ids(headwear)
    accessories = avatar.visible_part('earrings') + avatar.visible_part('glasses')
    shirt = avatar.part('shirt')
    trousers = avatar.part('trousers')
    shoes = avatar.part('shoes')
    costume_upper = avatar.divided_costume(True)
    costume_lower = avatar.divided_costume(False)
    wrists = avatar.part('wristwear') + avatar.part('gloves') + avatar.part('ring')
    extras = avatar.gltf.get('extras', {})
    exported_fit = 'steamboyOutfitItems' in extras
    outfit_head_pieces = avatar.part('head') if extras.get('steamboyOutfitHead') else []
    combined = avatar.combined_headwear(extras.get('steamboyOutfitItems', []))

    head_hair = []
    replacements = {}
    avatar.load_source(main)
    main_head = avatar.origins[avatar.joint_names.index('Head')]
    shift = outfit_head - main_head
    hair = []
    scalp = []
    hair_color = None
    if not headwear:
        hair = avatar.uncovered_hair()
    elif not outfit_head_pieces and hats & avatar.FITTED_HAIR_HATS.keys():
        _,scalp = avatar.scalp_parts(avatar.required_part('head'),main_head,-2)
        scalp = [(material,[attrs[0]+shift,*attrs[1:]],triangles) for material,attrs,triangles in scalp]
        if not exported_fit:
            hair_color = avatar.exported_hair_color()
    elif not exported_fit and hats & avatar.wardrobe_ids(avatar.part('headwear')):
        hair = avatar.hair_part()
    _, skin_tone = avatar.repair_scalp(avatar.required_part('head'))
    for material, attrs, triangles in hair:
        key = min(-2,min(replacements,default=0))-1
        replacements[key] = avatar.hair_albedo(material,skin_tone)
        head_hair.append((key, [attrs[0]+shift, *attrs[1:]], triangles))
    avatar.load_source(source)
    if exported_fit and headwear:
        head_hair = avatar.hair_part()
        if outfit_head_pieces and headwear:
            _,skin_tone = avatar.repair_scalp(outfit_head_pieces)
            _,scalp = avatar.scalp_parts(outfit_head_pieces,outfit_head,-2)
        replacements.update({material:avatar.hair_albedo(material,skin_tone)
                             for material in avatar.materials_of(head_hair)})
        if scalp:
            head_hair = avatar.clear_hatted_hair(head_hair,scalp,outfit_head)
            replacements[-2] = avatar.fitted_scalp(head_hair,replacements,skin_tone,outfit_head)
    else:
        headwear, fitted, replacements = avatar.fit_headwear(
            headwear,head_hair,replacements,outfit_head,scalp,skin_tone,hair_color)
        head_hair = [piece for piece in fitted if piece[0] != -2]
    if combined:
        avatar.build_combined_headgear(hero, combined + headwear + accessories, f'Armor_SB{code}', f'HatHair{code}')
    elif headwear:
        avatar.build_headgear(hero,headwear,accessories,head_hair,scalp,replacements,
                              project=f'Armor_SB{code}',hair_label=f'HatHair{code}')
    lower = trousers + shoes + costume_lower
    # The loader resolves the donor skirt material even after its mesh is hidden.
    avatar.variant('Armor_1043.Armor_1043_Lower', 'Pants',
                   {'Pants_': (lower, False)}, avatar.materials_of(lower), hero,
                   project=f'Armor_SBl{code}', keep=() if trousers or costume_lower else ('Leg_',),
                   stock_texture_prefixes=('_Upper_',))
    long_sleeve = avatar.build_upper(hero, shirt, wrists, costume_upper, f'Armor_SBu{code}')
    return long_sleeve, 'assembled' if scalp else 'separate' if headwear or combined else 'uncovered'


if __name__ == '__main__':
    long_right_sleeve, head_mode = outfit_models(Path(sys.argv[1]), Path(sys.argv[3]), sys.argv[4])
    if len(sys.argv) > 5:
        Path(sys.argv[5]).write_text('long' if long_right_sleeve else 'short',encoding='utf-8')
    if len(sys.argv) > 6:
        Path(sys.argv[6]).write_text(head_mode,encoding='utf-8')
