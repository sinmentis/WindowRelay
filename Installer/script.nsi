# INCLUDES
!include MUI2.nsh ;Modern interface
!include LogicLib.nsh ;nsDialogs
!include "DotNet.nsh"

# INIT
Name "WindowRelay"
InstallDir "$LOCALAPPDATA\WindowRelay"
OutFile "WindowRelay-Setup.exe"
RequestExecutionLevel user

# REFS
!define REG_UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\WindowRelay"
!define REG_AUTOSTART "Software\Microsoft\Windows\CurrentVersion\Run"
!define START_LINK_DIR "$STARTMENU\Programs\WindowRelay"
!define START_LINK_RUN "$STARTMENU\Programs\WindowRelay\WindowRelay.lnk"
!define START_LINK_UNINSTALLER "$STARTMENU\Programs\WindowRelay\Uninstall WindowRelay.lnk"
!define UNINSTALLER_NAME "WindowRelay-Uninstall.exe"
!define WEBSITE_LINK "https://github.com/sinmentis/WindowRelay"

# GRAPHICS
!define MUI_ICON "..\src\WindowRelay\new-flat-icon.ico"
!define MUI_UNICON "..\src\WindowRelay\new-flat-icon.ico"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "header.bmp"
!define MUI_HEADERIMAGE_UNBITMAP "header.bmp"
#!define MUI_WELCOMEFINISHPAGE_BITMAP "banner.bmp"
#!define MUI_UNWELCOMEFINISHPAGE_BITMAP "banner.bmp"

# TEXT AND SETTINGS
!define MUI_PAGE_HEADER_TEXT "WindowRelay"

!define MUI_FINISHPAGE_RUN "$INSTDIR\WindowRelay.exe"
;!define MUI_FINISHPAGE_RUN_TEXT "Run WindowRelay now."

;Do not skip to finish automatially
!define MUI_FINISHPAGE_NOAUTOCLOSE
!define MUI_UNFINISHPAGE_NOAUTOCLOSE

# PAGE DEFINITIONS
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

# LANGUAGES
!insertmacro MUI_LANGUAGE "English"

# INITIALIZATION AND ERROR CHECKING
Function .onInit
  ${HasDesktopRuntime10} $R0
  ${If} $R0 == 1
	;noop
  ${Else}
	MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION "The .NET 10 Desktop Runtime (x64) appears not to be installed.$\n$\nWindowRelay requires it to run: download it from https://dotnet.microsoft.com/download/dotnet/10.0 .$\n$\nDo you wish to proceed anyway?" IDOK proceedAnyway
		Abort ".NET 10 Desktop Runtime required to install"
	proceedAnyway:
  ${EndIf}
FunctionEnd

# CALLBACKS
Function RegisterApplication
	;Register uninstaller into Add/Remove panel (for local user only)
	WriteRegStr HKCU "${REG_UNINSTALL}" "DisplayName" "WindowRelay"
	WriteRegStr HKCU "${REG_UNINSTALL}" "DisplayIcon" "$\"$INSTDIR\WindowRelay.exe$\""
	WriteRegStr HKCU "${REG_UNINSTALL}" "Publisher" "WindowRelay contributors"
	WriteRegStr HKCU "${REG_UNINSTALL}" "DisplayVersion" "2.4.15"
	WriteRegDWord HKCU "${REG_UNINSTALL}" "EstimatedSize" 992 ;KB
	WriteRegStr HKCU "${REG_UNINSTALL}" "HelpLink" "${WEBSITE_LINK}"
	WriteRegStr HKCU "${REG_UNINSTALL}" "URLInfoAbout" "${WEBSITE_LINK}"
	WriteRegStr HKCU "${REG_UNINSTALL}" "InstallLocation" "$\"$INSTDIR$\""
	WriteRegStr HKCU "${REG_UNINSTALL}" "InstallSource" "$\"$EXEDIR$\""
	WriteRegDWord HKCU "${REG_UNINSTALL}" "NoModify" 1
	WriteRegDWord HKCU "${REG_UNINSTALL}" "NoRepair" 1
	WriteRegStr HKCU "${REG_UNINSTALL}" "UninstallString" "$\"$INSTDIR\${UNINSTALLER_NAME}$\""
	WriteRegStr HKCU "${REG_UNINSTALL}" "Comments" "Uninstalls WindowRelay."

	;Links
	SetShellVarContext current
	CreateDirectory "${START_LINK_DIR}"
	CreateShortCut "${START_LINK_RUN}" "$INSTDIR\WindowRelay.exe"
	CreateShortCut "${START_LINK_UNINSTALLER}" "$INSTDIR\${UNINSTALLER_NAME}"

	;Fix link with AppID
	ExecWait '"$INSTDIR\PostInstaller.exe" "${START_LINK_RUN}" "WindowRelay.MainForm"' $0
	DetailPrint "Post installation shortcut fix (returned $0)."
FunctionEnd

Function un.DeregisterApplication
	;Deregister uninstaller from Add/Remove panel
	DeleteRegKey HKCU "${REG_UNINSTALL}"

	;Leave the startup entry alone if it points to another copy.
	SetRegView 64
	ReadRegStr $R0 HKCU "${REG_AUTOSTART}" "WindowRelay"
	${If} $R0 == '$\"$INSTDIR\WindowRelay.exe$\"'
		DeleteRegValue HKCU "${REG_AUTOSTART}" "WindowRelay"
	${EndIf}
	SetRegView 32

	;Tab audio native messaging host
	DeleteRegKey HKCU "Software\Google\Chrome\NativeMessagingHosts\com.sinmentis.windowrelay"
	DeleteRegKey HKCU "Software\Microsoft\Edge\NativeMessagingHosts\com.sinmentis.windowrelay"
	Delete "$LOCALAPPDATA\OnTopReplicaPlusPlus\com.sinmentis.windowrelay.json"

	;Start menu links
	SetShellVarContext current
	RMDir /r "${START_LINK_DIR}"
FunctionEnd

# INSTALL SECTIONS
Section "!WindowRelay" WindowRelay
	SectionIn RO

	SetOutPath $INSTDIR
	SetOverwrite on

	;Ensure that old VistaControls.dll is removed
	Delete "$INSTDIR\VistaControls.dll"

	;Main installation: everything produced by "dotnet publish" (app, satellite assemblies, CREDITS/LICENSE)
	File /r "..\publish\*.*"

	;Post installer
	File "..\src\PostInstaller\bin\Release\PostInstaller.exe"
	File "..\src\PostInstaller\bin\Release\PostInstaller.exe.config"

	;Uninstaller
	WriteUninstaller "$INSTDIR\${UNINSTALLER_NAME}"
	Call RegisterApplication
SectionEnd

Section "Uninstall"
	;Remove the installation; legacy settings are kept for compatibility.
	RMDir /r "$INSTDIR"

	;Remove uninstaller
	Call un.DeregisterApplication
SectionEnd
