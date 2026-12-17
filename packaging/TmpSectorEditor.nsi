Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!define PRODUCT "TMP Sectorfile IDE"
!define PREVIOUS_PRODUCT "TMP Sector Editor"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\TmpSectorEditor"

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

Function .onInit
    ${IfNot} ${AtLeastWin10}
    ${OrIfNot} ${IsNativeAMD64}
        MessageBox MB_ICONSTOP "$(UnsupportedWindows)" /SD IDOK
        Abort
    ${EndIf}
FunctionEnd

Section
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
SectionEnd

Section "Uninstall"
    Delete "$INSTDIR\TmpSectorEditor.exe"
    IfFileExists "$INSTDIR\TmpSectorEditor.exe" 0 +2
        Abort
    Delete "$INSTDIR\ThirdPartyNotices.txt"
    Delete "$SMPROGRAMS\${PRODUCT}.lnk"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
