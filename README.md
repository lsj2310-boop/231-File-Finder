# 231 File Finder

빠른 파일·폴더 검색 프로그램입니다. [Everything](https://www.voidtools.com/)이 설치되어 있으면 Everything을 검색 엔진으로 사용하고, 없으면 자체 인덱스(NTFS MFT·USN 저널)로 동작합니다. 검색 결과를 **문서(노란색)** 표와 **폴더(파란색)** 표로 나누어 동시에 보여주고, **파일 속 내용까지 찾는 고급 검색**을 지원합니다.

![231 File Finder](docs/screenshot.png)

- 제작자: **Lee Sang Il**
- 지원: Windows 10 / 11 (.NET Framework 4.5 이상 기본 포함, 설치 불필요)

## 주요 기능

| 기능 | 설명 |
|---|---|
| 검색 엔진 | Everything IPC 연동(자동 실행·연결, 네트워크 드라이브 포함 Everything 인덱스 사용) 또는 231 자체 인덱스 |
| 자체 인덱스 | NTFS 드라이브는 MFT를 직접 읽어 인덱싱하고 USN 저널로 파일 변경을 실시간 반영 (관리자 권한) |
| 폴더 인덱스 | USB(FAT/exFAT)·네트워크 드라이브(Z: 등)·공유 폴더는 폴더 스캔 + 변경 감시 + 주기적 재스캔 (관리자 모드에서도 네트워크 드라이브 검색) |
| 두 개의 결과 표 | 문서 표(파일 아이콘 · 문서 · 확장자 색상 배지 · 문서 위치 · 수정 날짜), 폴더 표(폴더 아이콘 · 폴더 · 폴더 위치 · 수정 날짜) — 각각 따로 정렬·스크롤 |
| 정렬 | 제목 클릭으로 오름/내림 전환, 오른쪽 클릭·"정렬" 버튼으로 이름순/종류순/위치순/최신순/오래된순 선택 — 설정 유지 |
| 더블클릭 | 문서 → 문서 열기, 문서위치 → 위치 열기(해당 문서 선택), 폴더 → 폴더 열기, 폴더위치 → 상위 폴더 열기 |
| 고급 검색 | 파일 내용 검색: 한글(hwp, hwpx), Word, Excel, PowerPoint, PDF, 텍스트 — 이름·위치·종류·기간 조건 |
| 파일 종류 필터 | 모든 파일 / 문서 / 이미지 / 압축 / 동영상·음악 / 실행 파일 / 사용자 지정 확장자 |
| 제외 설정 | 제외 폴더, 숨김·시스템 파일, 파일 이름 패턴(`~$*;*.tmp`) |

## 검색 문법

| 입력 | 의미 |
|---|---|
| `보고서 품질` | 두 단어 모두 포함 |
| `품질\|고객` | 둘 중 하나 |
| `!임시` | 제외 |
| `"주간 보고"` | 띄어쓰기 포함 문구 |
| `*.xlsx`, `보고서_??` | 와일드카드 |
| `ext:hwp;pdf` | 확장자 지정 |
| `업무\보고` | `\`가 있으면 전체 경로에서 검색 |

## 사용 방법

1. [Releases](../../releases)에서 `231FileFinder.exe`를 받아 실행합니다.
   (서명되지 않은 프로그램이라 "Windows의 PC 보호"가 뜨면 **추가 정보 → 실행**)
2. [Everything](https://www.voidtools.com/ko-kr/downloads/)이 설치되어 있으면 자동으로 연결합니다. 드라이브·네트워크 드라이브 등 검색 범위는 Everything의 **도구 → 옵션 → 인덱스**에서 설정합니다.
   Everything이 없으면 자체 인덱스를 사용하며, 관리자 권한으로 실행하면 NTFS 드라이브를 빠르게 인덱싱합니다.
3. 검색창에 입력하면 바로 결과가 표시됩니다. 파일 내용을 찾으려면 **[고급 검색]** (Ctrl+Shift+F).

자세한 설명은 [사용법.txt](사용법.txt)를 참고하세요.

## 참고

- 설정: `%APPDATA%\231 File Finder\settings.ini`
- 인덱스: `%LOCALAPPDATA%\231 File Finder\index.dat`
- 고급 검색은 파일을 그때그때 열어 읽으므로 문서가 많으면 시간이 걸립니다. 암호가 걸린 문서와 스캔(이미지) PDF는 내용을 읽을 수 없습니다.

## 직접 빌드

- **Windows:** `build.bat` 실행 → `out\231FileFinder.exe` (Windows에 기본으로 있는 C# 컴파일러 사용)
- **Linux/macOS (Mono):** `./build.sh`
- 아이콘 다시 만들기: `python3 tools/make_icon.py` (Pillow 필요)

| 파일 | 내용 |
|---|---|
| `src/Everything.cs` | Everything IPC 클라이언트(WM_COPYDATA QUERY2), 결과 변환 |
| `src/Theme.cs`, `src/FileIcons.cs` | 색상·글꼴·스타일, 파일 종류 아이콘 |
| `src/Indexer.cs`, `src/MftReader.cs` | NTFS MFT·USN 저널 인덱스, 폴더 스캔, 인덱스 저장 |
| `src/Search.cs` | 검색 문법, 정렬, 문서 종류 |
| `src/ContentExtractor.cs`, `src/ContentSearch.cs` | 파일 내용 추출(HWP·OOXML·PDF 등)과 내용 검색 |
| `src/MainForm.cs`, `src/ResultPanel.cs` | 메인 화면, 결과 표 |
| `src/OptionsForm.cs`, `src/AdvancedSearchForm.cs` | 옵션, 고급 검색 창 |
| `src/NetDrives.cs` | 네트워크 드라이브 문자 → UNC 경로 변환 |
