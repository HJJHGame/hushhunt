# HushHunt 조명 패치 (v2 기준)

## 바뀐 파일 (Assets/Scripts/ 에 덮어쓰기)
| 파일 | 내용 |
|---|---|
| NightAtmosphere.cs | 달빛(MoonIntensity) 0.05 → 0, 환경광(FaintAmbient) 0.012 → 0. 달빛이 0이면 방향광을 아예 끄고 그림자도 끔. 씬에 남은 Reflection Probe 비활성화 |
| FogMotes.cs | 떠다니는 먼지 입자 투명도 0.35 → 0.12 (조명을 안 받는 입자라 어둠 속에서 하얀 점으로 보였음) |

그 외 파일은 건드리지 않았다. 게임 규칙/구조 변경 없음.

## 왜 밝았나
Linear 색 공간에서는 달빛 0.05 같은 작은 값도 화면에서는 꽤 밝게 보인다. 스크린샷은 손전등이 꺼진 상태("[T] Flashlight off")인데도 나무와 땅이 다 보였으므로, 손전등이 아니라 달빛/환경광이 원인이다.

## 직접 해야 하는 유니티 설정 (코드로 못 건드리는 것)
씬/프로젝트 설정 파일이 zip에 없어서 확인하지 못했다. 아래를 위에서부터 확인.

1. 진단 (1분): 게임 재생 중 Hierarchy의 Directional Light를 전부 끈다. 그래도 주변이 밝으면 3~8번 중 하나가 원인.
2. Window > Rendering > Lighting > Environment
   - Skybox Material: None
   - Environment Lighting > Source: Color, 색은 검정 (0,0,0)
   - Environment Reflections > Source: Custom (비워 둠), Intensity Multiplier: 0
3. 같은 창 Lighting 탭에서 구워 둔 빛이 있으면 지운다: Baked Global Illumination 끄기, Auto Generate 끄기, Generate Lighting 옆 드롭다운 > Clear Baked Data.
4. Hierarchy에 Directional Light 외의 Point/Spot Light, Reflection Probe, Light Probe Group, Volume(후처리)이 있으면 삭제. (HouseGlow, 봇, 상대 손전등은 코드가 런타임에 만드는 것이라 정상)
5. Edit > Project Settings > Graphics: Scriptable Render Pipeline Settings가 None인지 확인. URP/HDRP 에셋이 들어 있으면 알려줄 것 (설정 방법이 다르다).
6. Edit > Project Settings > Quality: 쓰는 품질 단계에서 Shadows = All Enabled (손전등 그림자). Pixel Light Count는 코드가 8로 맞춤.
7. Main Camera: HDR 체크 해제. 후처리 컴포넌트가 붙어 있으면 제거.
8. 나무 모델이 스스로 빛나는 경우: Project 창에서 나무 모델(.glb/.gltf) 선택 > Inspector > Materials의 Emission/Emissive 값을 검정(0)으로. 1번 진단에서 방향광을 꺼도 나무만 밝다면 이 경우.
9. exe 빌드에서만 밝다면: Project Settings > Graphics > Always Included Shaders에 Standard가 있는지, Fog Modes에 Linear가 포함됐는지 확인 (FogKeepLinear가 자동 처리하지만 메뉴 HushHunt > 선형 안개 포함 로 다시 실행 가능).

## 밝기/모양 조절 숫자
- NightAtmosphere.cs: MoonIntensity, FaintAmbient. 형체만 아주 희미하게 보이게 하려면 0.005 / 0.001부터.
- Flashlight.cs: SpotAngle 40 (작을수록 좁은 원, 예 32), LampIntensity 3.5 (밝기), CookieSoftStart 0.55 (클수록 가장자리가 딱딱, 작을수록 부드러움), SeekerOnVision 20 / HiderOnVision 15 (빛 거리).

## 달라지는 점
손전등을 끄면 화면이 거의 완전한 검정이 된다. (예전 문서의 "끄면 10m까지 보임" 규칙과 달라진다.) 이 규칙을 유지하려면 알려줄 것.
