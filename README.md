# 던전 서바이버

모바일(안드로이드)용 3D 탑다운 생존 슈터예요. 몰려오는 몬스터를 피해 **10분 동안 살아남으면** 승리해요.

## 게임 방법
- 화면 아무 곳이나 누르고 끌면 조이스틱이 나타나서 이동해요. (PC에서는 WASD / 방향키)
- 공격은 자동이에요. 몬스터를 잡으면 나오는 파란 보석으로 경험치를 모아요.
- 레벨이 오르면 능력 3개 중 하나를 골라요.
  - 무기: 마법 화살, 회전 칼날, 화염구, 번개
  - 강화: 힘의 반지(공격력), 시간의 모래(쿨타임), 바람의 장화(이동), 생명의 심장(체력), 자석 목걸이(보석 범위)
- 2분마다 **해골 왕** 보스가 나와요. 잡으면 골드를 많이 떨어뜨려요.
- 몬스터: 슬라임 → 박쥐(빠름) → 고블린 → 해골 순서로 섞여 나와요.
- 게임에서 모은 골드로 **스킬 트리**(공격 / 방어 / 유틸 10칸)를 영구 강화해요. 위 칸을 배워야 아래 칸이 열려요.

## 처음 열기
1. Fork에서 이 저장소를 Clone해요.
2. Unity Hub에서 **Add → Add project from disk**로 이 폴더를 열어요. (Unity 6)
3. 아무 씬에서나 **Play**를 누르면 게임이 시작돼요. Game 창은 세로 해상도(1080x1920)로 보세요.

## 블렌더 모델
- `Assets/Survivor/Blender/make_models.py`를 블렌더 Scripting 탭에서 열고 실행하면
  주인공, 슬라임, 박쥐, 고블린, 해골, 해골 왕 모델이 `Assets/Resources/Models`에 FBX로 저장돼요.
- 모델 파일이 없으면 게임은 기본 도형으로 대신 그려요.
- 모델이 뒤를 보고 있으면 `SurvivorGame.cs`의 `ModelYaw`를 180으로 바꾸세요.

## 안드로이드 APK 만들기
1. Unity Hub에서 이 Unity 버전에 **Android Build Support** 모듈을 설치해요.
2. 씬을 저장(File > Save)하고, 메뉴 **던전서바이버 > 1. 안드로이드 빌드 설정 적용**
3. **던전서바이버 > 2. 안드로이드 APK 빌드** → `Builds/DungeonSurvivor.apk`

## 파일
| 파일 | 하는 일 |
|---|---|
| `Assets/Survivor/Scripts/SurvivorGame.cs` | 게임 전체 (맵, 주인공, 몬스터, 무기, UI, 스킬트리, 효과음) |
| `Assets/Survivor/Blender/make_models.py` | 블렌더 모델 생성 + FBX 내보내기 |
| `Assets/Survivor/Editor/SurvivorBuild.cs` | 안드로이드 빌드 메뉴 |
