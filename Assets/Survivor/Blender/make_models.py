# 던전 서바이버 - 블렌더 모델 만들기 스크립트
# 블렌더 Scripting 탭에서 이 파일을 열고 Run Script(▶)를 누르면
# 주인공과 몬스터 로우폴리 모델을 만들어서 유니티 프로젝트의
# Assets/Resources/Models 폴더에 FBX로 저장해요.
#
# 모델은 블렌더 앞쪽(-Y)을 바라보게 만들고, 발밑이 원점(0,0,0)이에요.

import bpy
import math
import os

# 이 스크립트 파일 위치(.../Assets/Survivor/Blender)에서 프로젝트 폴더를 찾아요.
# 찾지 못하면 아래 경로를 써요.
DEFAULT_PROJECT = r"C:\Users\jinsy\game-clod"


def project_dir():
    here = ""
    try:
        here = bpy.path.abspath(bpy.context.space_data.text.filepath)
    except Exception:
        pass
    if here:
        d = os.path.dirname(here)
        for _ in range(4):
            if os.path.isdir(os.path.join(d, "Assets")):
                return d
            d = os.path.dirname(d)
    return DEFAULT_PROJECT


OUT = os.path.join(project_dir(), "Assets", "Resources", "Models")
os.makedirs(OUT, exist_ok=True)


def hexcol(h):
    h = h.lstrip("#")
    srgb = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    # 블렌더 색은 선형 공간이라 바꿔 줘요
    return tuple(((c + 0.055) / 1.055) ** 2.4 if c > 0.04045 else c / 12.92 for c in srgb)


def clear():
    MATS.clear()  # 지운 재질을 다시 쓰지 않게
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    for block in (bpy.data.meshes, bpy.data.materials):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


MATS = {}


def mat(h):
    if h in MATS:
        return MATS[h]
    m = bpy.data.materials.new("M_" + h.lstrip("#"))
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    col = hexcol(h)
    bsdf.inputs["Base Color"].default_value = (*col, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.85
    m.diffuse_color = (*col, 1.0)
    MATS[h] = m
    return m


def add(kind, loc, scale, color, rot=(0, 0, 0)):
    if kind == "cube":
        bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    elif kind == "sphere":
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.5, location=loc, rotation=rot)
    elif kind == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=0.5, location=loc, rotation=rot)
    elif kind == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.5, depth=1, location=loc, rotation=rot)
    elif kind == "cone":
        bpy.ops.mesh.primitive_cone_add(vertices=8, radius1=0.5, radius2=0, depth=1, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.scale = scale
    o.data.materials.append(mat(color))
    return o


def finish(name, parts):
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    bpy.ops.object.shade_flat()
    bpy.context.scene.cursor.location = (0, 0, 0)
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR")
    path = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
    )
    print("저장:", path)
    return o


# ---------------- 주인공: 파란 갑옷 기사 ----------------
def make_hero():
    P = []
    skin, armor, dark, steel, gold = "#f4c39a", "#3b5dc9", "#1a1c2c", "#c0cbdc", "#ffcd75"
    P.append(add("cube", (-0.17, 0, 0.3), (0.22, 0.26, 0.6), "#29366f"))     # 다리
    P.append(add("cube", (0.17, 0, 0.3), (0.22, 0.26, 0.6), "#29366f"))
    P.append(add("cube", (-0.17, -0.05, 0.05), (0.26, 0.36, 0.12), dark))   # 신발
    P.append(add("cube", (0.17, -0.05, 0.05), (0.26, 0.36, 0.12), dark))
    P.append(add("cube", (0, 0, 0.9), (0.66, 0.42, 0.62), armor))           # 몸통
    P.append(add("cube", (0, -0.22, 0.92), (0.4, 0.04, 0.4), gold))         # 가슴 문양
    P.append(add("cube", (0, 0, 0.62), (0.7, 0.46, 0.1), "#6b4a3a"))        # 벨트
    P.append(add("sphere", (-0.43, 0, 1.12), (0.3, 0.3, 0.3), steel))       # 어깨
    P.append(add("sphere", (0.43, 0, 1.12), (0.3, 0.3, 0.3), steel))
    P.append(add("cube", (-0.45, 0, 0.82), (0.16, 0.18, 0.5), armor))       # 팔
    P.append(add("cube", (0.45, 0, 0.82), (0.16, 0.18, 0.5), armor))
    P.append(add("sphere", (0, 0, 1.48), (0.52, 0.5, 0.52), skin))          # 머리
    P.append(add("sphere", (0, 0.02, 1.6), (0.58, 0.56, 0.42), steel))      # 투구
    P.append(add("cone", (0, 0.05, 1.92), (0.14, 0.14, 0.28), "#e43b44"))   # 투구 장식
    P.append(add("cube", (-0.11, -0.25, 1.48), (0.07, 0.03, 0.1), dark))    # 눈
    P.append(add("cube", (0.11, -0.25, 1.48), (0.07, 0.03, 0.1), dark))
    # 칼 (오른손, 앞으로)
    P.append(add("cube", (0.52, -0.25, 0.62), (0.1, 0.1, 0.12), "#6b4a3a"))
    P.append(add("cube", (0.52, -0.25, 0.72), (0.34, 0.08, 0.06), gold))
    P.append(add("cube", (0.52, -0.25, 1.18), (0.08, 0.04, 0.85), steel))
    # 방패 (왼손)
    P.append(add("cyl", (-0.6, -0.08, 0.85), (0.5, 0.5, 0.08), armor, rot=(0, math.radians(90), 0)))
    P.append(add("cyl", (-0.66, -0.08, 0.85), (0.22, 0.22, 0.06), gold, rot=(0, math.radians(90), 0)))
    finish("Hero", P)


# ---------------- 슬라임 ----------------
def make_slime():
    P = []
    P.append(add("sphere", (0, 0, 0.38), (1.0, 1.0, 0.78), "#38b764"))
    P.append(add("sphere", (0, 0, 0.12), (1.06, 1.06, 0.3), "#257179"))
    P.append(add("sphere", (0.22, -0.2, 0.62), (0.22, 0.12, 0.18), "#a7f070"))  # 빛 반사
    P.append(add("sphere", (-0.18, -0.42, 0.48), (0.16, 0.08, 0.2), "#1a1c2c"))
    P.append(add("sphere", (0.18, -0.42, 0.48), (0.16, 0.08, 0.2), "#1a1c2c"))
    P.append(add("cube", (0, -0.46, 0.3), (0.18, 0.04, 0.05), "#1a1c2c"))
    finish("Slime", P)


# ---------------- 박쥐 ----------------
def make_bat():
    P = []
    P.append(add("sphere", (0, 0, 1.1), (0.55, 0.5, 0.55), "#5d275d"))
    P.append(add("cone", (-0.16, 0, 1.42), (0.12, 0.12, 0.25), "#5d275d"))
    P.append(add("cone", (0.16, 0, 1.42), (0.12, 0.12, 0.25), "#5d275d"))
    P.append(add("cube", (-0.55, 0.05, 1.15), (0.7, 0.36, 0.05), "#333c57", rot=(0, math.radians(-15), 0)))
    P.append(add("cube", (0.55, 0.05, 1.15), (0.7, 0.36, 0.05), "#333c57", rot=(0, math.radians(15), 0)))
    P.append(add("sphere", (-0.1, -0.24, 1.16), (0.1, 0.06, 0.1), "#e43b44"))
    P.append(add("sphere", (0.1, -0.24, 1.16), (0.1, 0.06, 0.1), "#e43b44"))
    P.append(add("cone", (-0.06, -0.24, 0.98), (0.04, 0.04, 0.1), "#f4f4f4", rot=(math.radians(180), 0, 0)))
    P.append(add("cone", (0.06, -0.24, 0.98), (0.04, 0.04, 0.1), "#f4f4f4", rot=(math.radians(180), 0, 0)))
    finish("Bat", P)


# ---------------- 고블린 ----------------
def make_goblin():
    P = []
    skin = "#38b764"
    P.append(add("cube", (-0.13, 0, 0.22), (0.16, 0.2, 0.44), skin))
    P.append(add("cube", (0.13, 0, 0.22), (0.16, 0.2, 0.44), skin))
    P.append(add("cube", (0, 0, 0.6), (0.5, 0.34, 0.44), "#6b4a3a"))           # 옷
    P.append(add("cube", (-0.33, 0, 0.6), (0.12, 0.12, 0.4), skin))
    P.append(add("cube", (0.33, 0, 0.6), (0.12, 0.12, 0.4), skin))
    P.append(add("sphere", (0, 0, 1.08), (0.6, 0.55, 0.55), skin))             # 큰 머리
    P.append(add("cone", (-0.42, 0, 1.15), (0.14, 0.14, 0.42), skin, rot=(0, math.radians(-80), 0)))  # 귀
    P.append(add("cone", (0.42, 0, 1.15), (0.14, 0.14, 0.42), skin, rot=(0, math.radians(80), 0)))
    P.append(add("sphere", (-0.13, -0.25, 1.12), (0.12, 0.06, 0.12), "#ffcd75"))
    P.append(add("sphere", (0.13, -0.25, 1.12), (0.12, 0.06, 0.12), "#ffcd75"))
    P.append(add("cone", (0, -0.3, 1.0), (0.1, 0.1, 0.16), "#257179", rot=(math.radians(90), 0, 0)))  # 코
    P.append(add("cube", (0.36, -0.22, 0.55), (0.05, 0.05, 0.45), "#c0cbdc"))  # 단검
    finish("Goblin", P)


# ---------------- 해골 / 해골 왕 ----------------
def make_skeleton(name, king):
    P = []
    bone = "#e8e4d8"
    P.append(add("cube", (-0.12, 0, 0.3), (0.08, 0.08, 0.6), bone))
    P.append(add("cube", (0.12, 0, 0.3), (0.08, 0.08, 0.6), bone))
    P.append(add("cube", (0, 0, 0.62), (0.34, 0.16, 0.08), bone))              # 골반
    P.append(add("cube", (0, 0, 0.88), (0.06, 0.06, 0.5), bone))               # 등뼈
    for i in range(3):                                                         # 갈비뼈
        P.append(add("cube", (0, -0.02, 0.8 + i * 0.13), (0.42, 0.22, 0.04), bone))
    P.append(add("cube", (-0.3, 0, 0.9), (0.06, 0.06, 0.5), bone))
    P.append(add("cube", (0.3, 0, 0.9), (0.06, 0.06, 0.5), bone))
    P.append(add("sphere", (0, 0, 1.38), (0.46, 0.44, 0.44), "#f4f4f4"))       # 해골 머리
    P.append(add("cube", (0, -0.12, 1.2), (0.26, 0.2, 0.14), "#f4f4f4"))       # 턱
    eye = "#e43b44" if king else "#1a1c2c"
    P.append(add("sphere", (-0.1, -0.2, 1.4), (0.12, 0.06, 0.12), eye))
    P.append(add("sphere", (0.1, -0.2, 1.4), (0.12, 0.06, 0.12), eye))
    P.append(add("cube", (0.34, -0.15, 0.95), (0.05, 0.05, 0.8), "#94b0c2"))  # 칼
    if king:
        P.append(add("cyl", (0, 0, 1.64), (0.42, 0.42, 0.12), "#ffcd75"))      # 왕관
        for i in range(5):
            a = i / 5 * math.tau
            P.append(add("cone", (math.cos(a) * 0.18, math.sin(a) * 0.18, 1.78), (0.08, 0.08, 0.18), "#ffcd75"))
        P.append(add("cube", (0, 0.18, 0.95), (0.55, 0.06, 0.8), "#9e2835"))   # 망토
    finish(name, P)


clear()
make_hero()
clear()
make_slime()
clear()
make_bat()
clear()
make_goblin()
clear()
make_skeleton("Skeleton", False)
clear()
make_skeleton("SkeletonKing", True)
print("모든 모델을 저장했어요:", OUT)
