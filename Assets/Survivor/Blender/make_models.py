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
    elif kind == "torus":
        bpy.ops.mesh.primitive_torus_add(major_segments=12, minor_segments=6, major_radius=0.5, minor_radius=0.08, location=loc, rotation=rot)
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


# ---------------- 슬라임: 물방울 몸, 큰 눈, 벌린 입 ----------------
def make_slime():
    P = []
    body, dark, light = "#38b764", "#257179", "#a7f070"
    P.append(add("sphere", (0, 0, 0.42), (1.05, 1.05, 0.82), body))           # 몸
    P.append(add("cone", (0, 0.05, 0.98), (0.42, 0.42, 0.45), body, rot=(math.radians(-8), 0, 0)))  # 물방울 꼭지
    P.append(add("sphere", (0, 0, 0.1), (1.12, 1.12, 0.24), dark))           # 바닥 그림자
    for x, y in ((-0.48, -0.22), (0.5, -0.1), (0.1, 0.48)):                  # 흘러내린 방울
        P.append(add("sphere", (x, y, 0.08), (0.24, 0.24, 0.16), body))
    P.append(add("sphere", (0.26, -0.25, 0.75), (0.2, 0.12, 0.16), light))   # 빛 반사
    for sx in (-1, 1):                                                       # 큰 흰 눈 + 검은 눈동자
        P.append(add("sphere", (0.2 * sx, -0.42, 0.55), (0.26, 0.12, 0.3), "#f4f4f4"))
        P.append(add("sphere", (0.2 * sx, -0.49, 0.52), (0.13, 0.06, 0.16), "#1a1c2c"))
        P.append(add("sphere", (0.17 * sx + 0.03, -0.52, 0.58), (0.05, 0.02, 0.05), "#f4f4f4"))
    P.append(add("sphere", (0, -0.47, 0.3), (0.26, 0.08, 0.14), "#5d275d"))  # 입
    finish("Slime", P)


# ---------------- 박쥐: 큰 날개, 빨간 눈, 송곳니 ----------------
def make_bat():
    P = []
    fur, wing, bone = "#5d275d", "#333c57", "#1a1c2c"
    P.append(add("sphere", (0, 0, 1.1), (0.56, 0.5, 0.6), fur))              # 몸
    P.append(add("sphere", (0, -0.06, 1.42), (0.42, 0.38, 0.36), fur))       # 머리
    for sx in (-1, 1):
        P.append(add("cone", (0.16 * sx, 0, 1.68), (0.14, 0.1, 0.32), fur, rot=(0, math.radians(12 * sx), 0)))     # 귀
        P.append(add("cone", (0.16 * sx, -0.02, 1.66), (0.07, 0.05, 0.2), "#b55088", rot=(0, math.radians(12 * sx), 0)))
        P.append(add("sphere", (0.1 * sx, -0.22, 1.46), (0.1, 0.05, 0.1), "#e43b44"))   # 눈
        P.append(add("cone", (0.06 * sx, -0.2, 1.28), (0.04, 0.04, 0.1), "#f4f4f4", rot=(math.radians(180), 0, 0)))  # 송곳니
        # 날개: 뼈대 3개 + 막 3장
        for i, (ang, ln) in enumerate(((10, 0.95), (-15, 0.85), (-40, 0.7))):
            a = math.radians(ang)
            cx = sx * (0.3 + ln * 0.5 * math.cos(a))
            cz = 1.2 + ln * 0.5 * math.sin(a)
            P.append(add("cube", (cx, 0.05, cz), (ln, 0.05, 0.05), bone, rot=(0, -a * sx, 0)))
            P.append(add("cube", (cx, 0.06, cz - 0.12), (ln * 0.95, 0.03, 0.28), wing, rot=(0, -a * sx, 0)))
        P.append(add("cube", (0.12 * sx, 0, 0.78), (0.05, 0.05, 0.18), bone))   # 발
    finish("Bat", P)


# ---------------- 고블린: 구부정한 몸, 긴 귀, 나무 몽둥이 ----------------
def make_goblin():
    P = []
    skin, dark, cloth, wood = "#38b764", "#257179", "#6b4a3a", "#a0522d"
    for sx in (-1, 1):
        P.append(add("cube", (0.13 * sx, 0, 0.18), (0.15, 0.18, 0.36), skin))      # 다리
        P.append(add("cube", (0.13 * sx, -0.06, 0.04), (0.2, 0.3, 0.08), dark))    # 발
    P.append(add("cube", (0, 0, 0.42), (0.46, 0.32, 0.22), cloth))               # 허리 천
    P.append(add("sphere", (0, 0.04, 0.68), (0.56, 0.44, 0.5), skin))           # 배
    P.append(add("cube", (0, 0.08, 0.7), (0.5, 0.36, 0.3), cloth))              # 조끼
    P.append(add("sphere", (0, -0.06, 1.12), (0.62, 0.56, 0.52), skin))         # 큰 머리
    for sx in (-1, 1):
        P.append(add("cone", (0.44 * sx, 0.02, 1.2), (0.13, 0.08, 0.5), skin, rot=(0, math.radians(-75 * sx), 0)))   # 귀
        P.append(add("sphere", (0.14 * sx, -0.3, 1.18), (0.15, 0.06, 0.12), "#ffcd75"))   # 눈
        P.append(add("sphere", (0.14 * sx, -0.33, 1.18), (0.06, 0.03, 0.08), "#1a1c2c"))
        P.append(add("cube", (0.14 * sx, -0.3, 1.3), (0.16, 0.04, 0.04), dark, rot=(0, math.radians(-15 * sx), 0)))   # 눈썹
        P.append(add("cube", (0.34 * sx, 0, 0.7), (0.12, 0.12, 0.42), skin, rot=(0, math.radians(15 * sx), 0)))       # 팔
    P.append(add("cone", (0, -0.36, 1.06), (0.12, 0.12, 0.22), dark, rot=(math.radians(100), 0, 0)))  # 코
    P.append(add("cube", (0, -0.3, 0.94), (0.24, 0.04, 0.04), "#1a1c2c"))                            # 입
    P.append(add("cone", (-0.06, -0.31, 0.97), (0.04, 0.04, 0.07), "#f4f4f4"))                       # 이빨
    # 몽둥이 (오른손)
    P.append(add("cyl", (0.42, -0.22, 0.72), (0.09, 0.09, 0.7), wood, rot=(math.radians(-25), 0, 0)))
    P.append(add("sphere", (0.42, -0.38, 1.06), (0.26, 0.26, 0.3), wood))
    finish("Goblin", P)


# ---------------- 해골 / 해골 왕 ----------------
def make_skeleton(name, king):
    P = []
    bone, shade = ("#f4f0e0", "#c0b8a0")
    s = 1.0
    for sx in (-1, 1):
        P.append(add("cube", (0.12 * sx, 0, 0.18), (0.08, 0.08, 0.34), bone))      # 정강이
        P.append(add("sphere", (0.12 * sx, 0, 0.37), (0.11, 0.11, 0.1), shade))    # 무릎
        P.append(add("cube", (0.12 * sx, 0, 0.55), (0.09, 0.09, 0.34), bone))      # 허벅지
        P.append(add("cube", (0.12 * sx, -0.05, 0.03), (0.12, 0.2, 0.06), bone))   # 발
    P.append(add("cube", (0, 0, 0.74), (0.36, 0.18, 0.1), bone))                 # 골반
    P.append(add("cube", (0, 0.04, 0.95), (0.07, 0.07, 0.42), shade))            # 등뼈
    for i in range(4):                                                           # 갈비뼈 (고리)
        P.append(add("torus", (0, 0, 0.9 + i * 0.09), (0.4 - i * 0.02, 0.28, 0.5), bone))
    P.append(add("cube", (0, 0, 1.24), (0.5, 0.14, 0.07), bone))                 # 쇄골
    for sx in (-1, 1):
        P.append(add("sphere", (0.26 * sx, 0, 1.24), (0.11, 0.11, 0.11), shade))   # 어깨
        P.append(add("cube", (0.3 * sx, 0, 1.06), (0.06, 0.06, 0.32), bone))       # 위팔
        P.append(add("cube", (0.32 * sx, -0.08, 0.82), (0.05, 0.05, 0.3), bone, rot=(math.radians(-20), 0, 0)))  # 아래팔
    P.append(add("cube", (0, 0, 1.31), (0.06, 0.06, 0.1), shade))                # 목
    P.append(add("sphere", (0, 0, 1.52), (0.42, 0.42, 0.4), bone))               # 해골
    P.append(add("cube", (0, -0.08, 1.33), (0.26, 0.24, 0.1), bone))             # 턱
    eye = "#e43b44" if king else "#1a1c2c"
    for sx in (-1, 1):
        P.append(add("sphere", (0.09 * sx, -0.18, 1.54), (0.12, 0.08, 0.13), eye))   # 눈구멍
    P.append(add("cone", (0, -0.2, 1.43), (0.05, 0.03, 0.06), "#1a1c2c", rot=(math.radians(180), 0, 0)))  # 코구멍
    for i in range(4):
        P.append(add("cube", (-0.075 + i * 0.05, -0.2, 1.34), (0.03, 0.02, 0.05), "#1a1c2c"))  # 이빨 사이
    # 녹슨 칼 (오른손)
    P.append(add("cube", (0.34, -0.25, 0.72), (0.05, 0.05, 0.12), "#6b4a3a"))
    P.append(add("cube", (0.34, -0.25, 0.8), (0.2, 0.06, 0.04), "#566c86"))
    P.append(add("cube", (0.34, -0.25, 1.15), (0.06, 0.03, 0.66), "#94b0c2"))
    if king:
        P.append(add("cube", (0, 0.2, 0.95), (0.6, 0.05, 0.85), "#9e2835"))      # 망토
        P.append(add("cube", (0, 0.16, 1.3), (0.62, 0.08, 0.1), "#ffcd75"))      # 망토 장식
        P.append(add("cyl", (0, 0, 1.76), (0.4, 0.4, 0.1), "#ffcd75"))           # 왕관
        for i in range(5):
            a = i / 5 * math.tau
            P.append(add("cone", (math.cos(a) * 0.17, math.sin(a) * 0.17, 1.88), (0.07, 0.07, 0.18), "#ffcd75"))
        P.append(add("sphere", (0, -0.2, 1.78), (0.08, 0.04, 0.08), "#e43b44"))  # 왕관 보석
        P.append(add("cyl", (-0.32, -0.12, 0.95), (0.4, 0.4, 0.06), "#566c86", rot=(0, math.radians(90), 0)))  # 방패
    finish(name, P)


# ---------------- 해골마: 뼈만 남은 말, 빨간 눈, 보라색 유령 갈기 ----------------
def make_skeleton_horse():
    P = []
    bone, dark, eye, ghost = "#e8e4d8", "#b8b2a2", "#ff2d2d", "#7b3fb0"
    # 등뼈
    for i in range(7):
        y = 0.75 - i * 0.25
        P.append(add("sphere", (0, y, 1.25 + 0.04 * math.sin(i)), (0.16, 0.2, 0.14), bone))
    # 갈비뼈 (도넛을 세워서)
    for i in range(4):
        y = 0.45 - i * 0.22
        P.append(add("torus", (0, y, 0.98), (0.75, 0.75, 1.1), bone, rot=(math.radians(90), 0, 0)))
    # 골반
    P.append(add("cube", (0, -0.85, 1.15), (0.55, 0.35, 0.3), dark))
    # 목
    for i in range(4):
        P.append(add("sphere", (0, 0.9 + i * 0.16, 1.35 + i * 0.18), (0.14, 0.14, 0.16), bone))
    # 머리 (길쭉한 말 두개골)
    P.append(add("cube", (0, 1.55, 2.0), (0.34, 0.75, 0.34), bone, rot=(math.radians(-30), 0, 0)))
    P.append(add("cube", (0, 1.85, 1.78), (0.26, 0.4, 0.2), dark, rot=(math.radians(-30), 0, 0)))   # 코
    for sx in (-1, 1):
        P.append(add("sphere", (0.16 * sx, 1.35, 2.18), (0.13, 0.13, 0.13), "#1a1c2c"))          # 눈구멍
        P.append(add("sphere", (0.17 * sx, 1.32, 2.2), (0.07, 0.07, 0.07), eye))                  # 빨간 눈
        P.append(add("cone", (0.12 * sx, 1.3, 2.42), (0.1, 0.1, 0.22), bone))                      # 귀
    # 다리 4개 (허벅지, 정강이, 발굽)
    for sx in (-1, 1):
        for y, ang in ((0.55, 15), (-0.75, -15)):
            P.append(add("cyl", (0.24 * sx, y, 0.78), (0.14, 0.14, 0.55), bone, rot=(math.radians(ang), 0, 0)))
            P.append(add("cyl", (0.24 * sx, y - 0.05, 0.3), (0.1, 0.1, 0.5), bone))
            P.append(add("cube", (0.24 * sx, y - 0.05, 0.05), (0.18, 0.22, 0.1), "#333c57"))
    # 유령 갈기와 꼬리
    for i in range(4):
        P.append(add("cone", (0, 0.95 + i * 0.16, 1.6 + i * 0.18), (0.18, 0.3, 0.35), ghost, rot=(math.radians(150), 0, 0)))
    P.append(add("cone", (0, -1.15, 1.1), (0.22, 0.22, 0.7), ghost, rot=(math.radians(-130), 0, 0)))
    # 위에서는 +Y를 앞으로 만들었으니, 다른 모델처럼 -Y를 보게 180도 돌려요
    for o in P:
        o.location = (-o.location.x, -o.location.y, o.location.z)
        o.rotation_euler.z += math.pi
    finish("SkeletonHorse", P)


# ================= 환경(숲) 모델 =================
import random


def jitter(o, amount, seed):
    """로우폴리 느낌이 나게 꼭짓점을 살짝 흔들어요"""
    rnd = random.Random(seed)
    for v in o.data.vertices:
        v.co.x += rnd.uniform(-amount, amount)
        v.co.y += rnd.uniform(-amount, amount)
        v.co.z += rnd.uniform(-amount, amount)
    return o


def make_tree_round():
    P = []
    P.append(add("cyl", (0, 0, 0.7), (0.38, 0.38, 1.4), "#6b4a3a"))            # 줄기
    P.append(add("cone", (0, 0, 0.12), (0.7, 0.7, 0.3), "#5a3d30"))            # 뿌리 퍼짐
    P.append(add("cyl", (0.3, 0, 1.25), (0.14, 0.14, 0.6), "#6b4a3a", rot=(0, math.radians(40), 0)))  # 가지
    P.append(jitter(add("ico", (0, 0, 2.2), (2.0, 2.0, 1.7), "#257179"), 0.08, 1))
    P.append(jitter(add("ico", (0.45, -0.3, 2.75), (1.4, 1.4, 1.2), "#2f8f5a"), 0.07, 2))
    P.append(jitter(add("ico", (-0.5, 0.35, 2.6), (1.2, 1.2, 1.0), "#38b764"), 0.06, 3))
    P.append(jitter(add("ico", (0.1, 0.1, 3.2), (0.9, 0.9, 0.8), "#4fc76e"), 0.05, 4))
    finish("TreeRound", P)


def make_tree_pine():
    P = []
    P.append(add("cyl", (0, 0, 0.5), (0.3, 0.3, 1.0), "#5a3d30"))
    for i, (z, r) in enumerate(((1.2, 1.9), (2.1, 1.5), (2.9, 1.1), (3.6, 0.7))):
        P.append(jitter(add("cone", (0, 0, z), (r, r, 1.3), "#1f5f4f" if i % 2 == 0 else "#257161"), 0.05, 10 + i))
    finish("TreePine", P)


def make_tree_dead():
    P = []
    P.append(add("cyl", (0, 0, 1.1), (0.32, 0.32, 2.2), "#4a3a35"))
    for i, (ang, z, tilt) in enumerate(((0, 1.6, 45), (130, 1.9, 50), (240, 1.3, 55), (60, 2.2, 35))):
        a = math.radians(ang)
        P.append(add("cyl", (0.35 * math.cos(a), 0.35 * math.sin(a), z), (0.1, 0.1, 0.9), "#4a3a35",
                     rot=(0, math.radians(tilt), a)))
    finish("TreeDead", P)


def make_rock(name, seed, col, s):
    P = []
    rnd = random.Random(seed)
    P.append(jitter(add("ico", (0, 0, 0.35 * s), (1.3 * s, 1.0 * s, 0.8 * s), col), 0.1 * s, seed))
    P.append(jitter(add("ico", (0.45 * s, 0.25 * s, 0.22 * s), (0.6 * s, 0.55 * s, 0.45 * s), "#73839b"), 0.06 * s, seed + 1))
    if rnd.random() < 0.9:
        P.append(add("sphere", (-0.2 * s, -0.1 * s, 0.68 * s), (0.6 * s, 0.5 * s, 0.12 * s), "#5f9e4f"))  # 이끼
    finish(name, P)


def make_bush():
    P = []
    for i, (x, y, z, r) in enumerate(((0, 0, 0.35, 1.0), (0.45, 0.2, 0.3, 0.75), (-0.4, -0.15, 0.28, 0.7), (0.05, -0.35, 0.45, 0.6))):
        P.append(jitter(add("ico", (x, y, z), (r, r, r * 0.8), "#2f8f5a" if i % 2 else "#38b764"), 0.05, 20 + i))
    for x, y, z in ((0.3, -0.45, 0.5), (-0.35, -0.4, 0.4), (0.1, 0.1, 0.78)):  # 열매
        P.append(add("sphere", (x, y, z), (0.12, 0.12, 0.12), "#e43b44"))
    finish("Bush", P)


def make_stump():
    P = []
    P.append(add("cyl", (0, 0, 0.25), (0.7, 0.7, 0.5), "#6b4a3a"))
    P.append(add("cyl", (0, 0, 0.51), (0.6, 0.6, 0.04), "#c2a07a"))
    P.append(add("torus", (0, 0, 0.53), (0.6, 0.6, 0.3), "#8a6a4f"))
    for a in (0, 120, 240):
        r = math.radians(a)
        P.append(add("cone", (0.4 * math.cos(r), 0.4 * math.sin(r), 0.08), (0.35, 0.35, 0.2), "#5a3d30"))
    P.append(add("cyl", (0.45, -0.2, 0.62), (0.05, 0.05, 0.16), "#f4f4f4"))      # 작은 버섯
    P.append(add("sphere", (0.45, -0.2, 0.72), (0.22, 0.22, 0.12), "#e43b44"))
    finish("Stump", P)


def make_mushrooms():
    P = []
    for i, (x, y, h, r) in enumerate(((0, 0, 0.45, 0.5), (0.4, 0.25, 0.3, 0.32), (-0.3, 0.3, 0.22, 0.25))):
        P.append(add("cyl", (x, y, h / 2), (0.14 * r * 2, 0.14 * r * 2, h), "#f4f4f4"))
        P.append(add("sphere", (x, y, h), (r, r, r * 0.55), "#e43b44" if i != 1 else "#b13e53"))
        P.append(add("sphere", (x + r * 0.2, y - r * 0.2, h + r * 0.22), (r * 0.18, r * 0.18, r * 0.08), "#f4f4f4"))
    finish("Mushrooms", P)


def make_grass():
    P = []
    rnd = random.Random(7)
    for i in range(9):
        a = rnd.uniform(0, math.tau)
        d = rnd.uniform(0, 0.3)
        P.append(add("cone", (d * math.cos(a), d * math.sin(a), 0.2), (0.12, 0.05, 0.45), "#5fbf55" if i % 2 else "#4f9f45",
                     rot=(rnd.uniform(-0.3, 0.3), rnd.uniform(-0.3, 0.3), a)))
    finish("Grass", P)


def make_flowers():
    P = []
    rnd = random.Random(9)
    for i, col in enumerate(("#ffcd75", "#f4f4f4", "#41a6f6", "#ef7d57")):
        x, y = rnd.uniform(-0.35, 0.35), rnd.uniform(-0.35, 0.35)
        P.append(add("cyl", (x, y, 0.15), (0.03, 0.03, 0.3), "#38b764"))
        P.append(add("ico", (x, y, 0.32), (0.16, 0.16, 0.08), col))
        P.append(add("sphere", (x, y, 0.35), (0.06, 0.06, 0.04), "#ffcd75" if col != "#ffcd75" else "#ef7d57"))
    finish("Flowers", P)


def make_log():
    P = []
    P.append(add("cyl", (0, 0, 0.28), (0.55, 0.55, 2.2), "#6b4a3a", rot=(0, math.radians(90), 0)))
    P.append(add("cyl", (1.11, 0, 0.28), (0.45, 0.45, 0.03), "#c2a07a", rot=(0, math.radians(90), 0)))
    P.append(add("cyl", (-1.11, 0, 0.28), (0.45, 0.45, 0.03), "#c2a07a", rot=(0, math.radians(90), 0)))
    P.append(add("sphere", (0.2, 0, 0.55), (0.9, 0.5, 0.12), "#5f9e4f"))
    finish("Log", P)


def make_ruin():
    P = []
    P.append(add("cube", (0, 0, 0.1), (1.3, 1.3, 0.2), "#73839b"))
    P.append(add("cube", (0, 0, 1.1), (0.7, 0.7, 1.9), "#94b0c2"))
    P.append(jitter(add("cube", (0, 0, 2.2), (0.8, 0.8, 0.3), "#73839b"), 0.05, 31))
    P.append(add("cube", (0.6, 0.5, 0.2), (0.5, 0.4, 0.35), "#94b0c2", rot=(0.2, 0.1, 0.5)))
    P.append(add("sphere", (-0.2, -0.36, 1.4), (0.5, 0.1, 0.9), "#38b764"))      # 덩굴
    finish("Ruin", P)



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
clear()
make_skeleton_horse()
for fn in (make_tree_round, make_tree_pine, make_tree_dead, make_bush, make_stump,
           make_mushrooms, make_grass, make_flowers, make_log, make_ruin):
    clear()
    fn()
clear()
make_rock("Rock", 41, "#94b0c2", 1.0)
clear()
make_rock("RockBig", 42, "#8696aa", 1.8)
print("모든 모델을 저장했어요:", OUT)
