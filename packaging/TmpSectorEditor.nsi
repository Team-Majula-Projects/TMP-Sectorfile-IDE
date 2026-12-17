Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "Sections.nsh"
!include "FileFunc.nsh"
!include "${ASSOCIATION_INCLUDE}"

!define PRODUCT "TMP Sectorfile IDE"
!define PREVIOUS_PRODUCT "TMP Sector Editor"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\TmpSectorEditor"
!define ASSOCIATION_KEY "Software\TMP\SectorEditor\Installed"
!define CAPABILITIES "${ASSOCIATION_KEY}\Capabilities"
!define SECTOR_PROGID "TMP.SectorfileIDE.SectorFile"
!define LEGACY_PROGID "TMP.SectorEditor.SectorFile"

Name "${PRODUCT}"
OutFile "${SETUP_EXE}"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT}"
InstallDirRegKey HKCU "${UNINSTALL_KEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
VIProductVersion "${PACKAGE_VERSION}.0"
VIAddVersionKey "ProductName" "${PRODUCT}"
VIAddVersionKey "FileDescription" "${PRODUCT} Setup"
VIAddVersionKey "FileVersion" "${PACKAGE_VERSION}"
VIAddVersionKey "ProductVersion" "${PACKAGE_VERSION}"
VIAddVersionKey "LegalCopyright" ""

!define MUI_ICON "..\assets\tmp_icon.ico"
!define MUI_UNICON "..\assets\tmp_icon.ico"
!define MUI_ABORTWARNING

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\TmpSectorEditor.exe"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Russian"

LangString UnsupportedWindows ${LANG_ENGLISH} "${PRODUCT} requires 64-bit Windows 10 or later on an x64 PC."
LangString UnsupportedWindows ${LANG_RUSSIAN} "Для ${PRODUCT} нужна 64-разрядная Windows 10 или новее на ПК с x64."
LangString DesktopShortcut ${LANG_ENGLISH} "Create a desktop shortcut"
LangString DesktopShortcut ${LANG_RUSSIAN} "Создать ярлык на рабочем столе"
LangString EditorDescription ${LANG_ENGLISH} "IVAO Aurora sector file editor"
LangString EditorDescription ${LANG_RUSSIAN} "Редактор секторных файлов IVAO Aurora"
LangString SectorFileDescription ${LANG_ENGLISH} "IVAO Aurora sector file"
LangString SectorFileDescription ${LANG_RUSSIAN} "Секторный файл IVAO Aurora"

!macro RegisterSectorExtension EXTENSION
    WriteRegStr HKCU "Software\Classes\${EXTENSION}\OpenWithProgids" "${SECTOR_PROGID}" ""
    WriteRegStr HKCU "${CAPABILITIES}\FileAssociations" "${EXTENSION}" "${SECTOR_PROGID}"
    ReadRegStr $0 HKCU "Software\Classes\${EXTENSION}" ""
    ${If} $0 == "${LEGACY_PROGID}"
        WriteRegStr HKCU "${ASSOCIATION_KEY}\LegacyDefaults" "${EXTENSION}" "${LEGACY_PROGID}"
        WriteRegStr HKCU "Software\Classes\${EXTENSION}" "" "${SECTOR_PROGID}"
    ${ElseIf} $0 == ""
        ReadRegStr $0 HKCR "${EXTENSION}" ""
        ${If} $0 == ""
            WriteRegStr HKCU "Software\Classes\${EXTENSION}" "" "${SECTOR_PROGID}"
        ${EndIf}
    ${EndIf}
!macroend

!macro UnregisterSectorExtension EXTENSION
    ReadRegStr $0 HKCU "Software\Classes\${EXTENSION}" ""
    ${If} $0 == "${SECTOR_PROGID}"
        ReadRegStr $0 HKCU "${ASSOCIATION_KEY}\LegacyDefaults" "${EXTENSION}"
        ReadRegStr $1 HKCU "Software\Classes\${LEGACY_PROGID}\shell\open\command" ""
        ${If} $0 == "${LEGACY_PROGID}"
        ${AndIf} $1 != ""
            WriteRegStr HKCU "Software\Classes\${EXTENSION}" "" "${LEGACY_PROGID}"
        ${Else}
            DeleteRegValue HKCU "Software\Classes\${EXTENSION}" ""
        ${EndIf}
    ${EndIf}
    DeleteRegValue HKCU "Software\Classes\${EXTENSION}\OpenWithProgids" "${SECTOR_PROGID}"
!macroend

Section "${PRODUCT}"
    SectionIn RO
    SetOutPath "$INSTDIR"
    File /oname=TmpSectorEditor.exe "${APP_EXE}"
    File /oname=ThirdPartyNotices.txt "${NOTICES_FILE}"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\${PRODUCT}.lnk" "$INSTDIR\TmpSectorEditor.exe"
    ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "DisplayName"
    ${If} $0 == "${PREVIOUS_PRODUCT}"
        Delete "$SMPROGRAMS\${PREVIOUS_PRODUCT}.lnk"
    ${EndIf}
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${PRODUCT}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${PACKAGE_VERSION}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\TmpSectorEditor.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1

    WriteRegStr HKCU "Software\Classes\${SECTOR_PROGID}" "" "$(SectorFileDescription)"
    WriteRegStr HKCU "Software\Classes\${SECTOR_PROGID}\DefaultIcon" "" '$\"$INSTDIR\TmpSectorEditor.exe$\",0'
    WriteRegStr HKCU "Software\Classes\${SECTOR_PROGID}\shell\open\command" "" '$\"$INSTDIR\TmpSectorEditor.exe$\" $\"%1$\"'
    WriteRegStr HKCU "${CAPABILITIES}" "ApplicationName" "${PRODUCT}"
    WriteRegStr HKCU "${CAPABILITIES}" "ApplicationDescription" "$(EditorDescription)"
    ReadRegStr $0 HKCU "Software\RegisteredApplications" "${PRODUCT}"
    ${If} $0 != "${CAPABILITIES}"
        WriteRegStr HKCU "${ASSOCIATION_KEY}" "PreviousRegisteredApplication" "$0"
    ${EndIf}
    WriteRegStr HKCU "Software\RegisteredApplications" "${PRODUCT}" "${CAPABILITIES}"
    !insertmacro ForEachSectorExtension RegisterSectorExtension
    System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd

Section /o "$(DesktopShortcut)" SEC_DESKTOP
    ReadRegDWORD $0 HKCU "${ASSOCIATION_KEY}" "DesktopShortcut"
    ${If} $0 == 1
    ${OrIfNot} ${FileExists} "$DESKTOP\${PRODUCT}.lnk"
        ClearErrors
        CreateShortcut "$DESKTOP\${PRODUCT}.lnk" "$INSTDIR\TmpSectorEditor.exe"
        ${IfNot} ${Errors}
            WriteRegDWORD HKCU "${ASSOCIATION_KEY}" "DesktopShortcut" 1
        ${EndIf}
    ${EndIf}
SectionEnd

Section "-RemoveDeselectedShortcut"
    SectionGetFlags ${SEC_DESKTOP} $0
    IntOp $0 $0 & ${SF_SELECTED}
    ${If} $0 == 0
        ReadRegDWORD $0 HKCU "${ASSOCIATION_KEY}" "DesktopShortcut"
        ${If} $0 == 1
            Delete "$DESKTOP\${PRODUCT}.lnk"
            DeleteRegValue HKCU "${ASSOCIATION_KEY}" "DesktopShortcut"
        ${EndIf}
    ${EndIf}
SectionEnd

Function .onInit
    ${IfNot} ${AtLeastWin10}
    ${OrIfNot} ${IsNativeAMD64}
        MessageBox MB_ICONSTOP "$(UnsupportedWindows)" /SD IDOK
        Abort
    ${EndIf}
    SetRegView 64
    SetShellVarContext current
    ReadRegDWORD $0 HKCU "${ASSOCIATION_KEY}" "DesktopShortcut"
    ${If} $0 == 1
    ${AndIf} ${FileExists} "$DESKTOP\${PRODUCT}.lnk"
        !insertmacro SelectSection ${SEC_DESKTOP}
    ${EndIf}
    ${GetParameters} $0
    ${GetOptions} $0 "/DesktopShortcut=" $1
    ${If} $1 == "1"
        !insertmacro SelectSection ${SEC_DESKTOP}
    ${ElseIf} $1 == "0"
        !insertmacro UnselectSection ${SEC_DESKTOP}
    ${EndIf}
FunctionEnd

Function un.onInit
    SetRegView 64
    SetShellVarContext current
FunctionEnd

Section "Uninstall"
    Delete "$INSTDIR\TmpSectorEditor.exe"
    IfFileExists "$INSTDIR\TmpSectorEditor.exe" 0 +2
        Abort
    Delete "$INSTDIR\ThirdPartyNotices.txt"
    Delete "$SMPROGRAMS\${PRODUCT}.lnk"
    ReadRegDWORD $0 HKCU "${ASSOCIATION_KEY}" "DesktopShortcut"
    ${If} $0 == 1
        Delete "$DESKTOP\${PRODUCT}.lnk"
    ${EndIf}
    !insertmacro ForEachSectorExtension UnregisterSectorExtension
    ReadRegStr $0 HKCU "Software\RegisteredApplications" "${PRODUCT}"
    ${If} $0 == "${CAPABILITIES}"
        ReadRegStr $0 HKCU "${ASSOCIATION_KEY}" "PreviousRegisteredApplication"
        ${If} $0 != ""
            WriteRegStr HKCU "Software\RegisteredApplications" "${PRODUCT}" "$0"
        ${Else}
            DeleteRegValue HKCU "Software\RegisteredApplications" "${PRODUCT}"
        ${EndIf}
    ${EndIf}
    DeleteRegKey HKCU "Software\Classes\${SECTOR_PROGID}"
    DeleteRegKey HKCU "${ASSOCIATION_KEY}"
    System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
