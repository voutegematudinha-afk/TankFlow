Unicode true
!include "LogicLib.nsh"
!include "x64.nsh"

Name "TankFlow"
OutFile "${SETUP}"
InstallDir "$LOCALAPPDATA\Programs\TankFlow"
RequestExecutionLevel user
SetCompressor /SOLID lzma
Icon "${APP_ICON}"
UninstallIcon "${APP_ICON}"

!define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\TankFlow"
!define RuntimeKey "SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx"

Page instfiles
UninstPage uninstConfirm
UninstPage instfiles
LoadLanguageFile "${NSISDIR}/Contrib/Language files/PortugueseBR.nlf"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "Este pacote do TankFlow requer Windows de 64 bits." /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  Call CheckAppClosed
  Push "Microsoft.WindowsDesktop.App"
  Call HasRuntime
  Pop $0
  Push "Microsoft.AspNetCore.App"
  Call HasRuntime
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 0
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "Instale o .NET Desktop Runtime 10 e o ASP.NET Core Runtime 10 para Windows x64 e execute este instalador novamente.$\r$\n$\r$\nAbrir a página da Microsoft?" /SD IDNO IDNO SkipDownload
    ExecShell "open" "https://dotnet.microsoft.com/download/dotnet/10.0"
SkipDownload:
    Abort
  ${EndIf}
FunctionEnd

Function HasRuntime
  Exch $2
  Push $3
  Push $4
  StrCpy $3 0
  loop:
    EnumRegValue $4 HKLM "${RuntimeKey}\$2" $3
    ${If} $4 == ""
      StrCpy $2 0
      Goto finished
    ${EndIf}
    StrCpy $4 $4 5
    ${If} $4 == "10.0."
      StrCpy $2 1
      Goto finished
    ${EndIf}
    IntOp $3 $3 + 1
    Goto loop
  finished:
  Pop $4
  Pop $3
  Exch $2
FunctionEnd

!macro DefineAppClosedCheck PREFIX
Function ${PREFIX}CheckAppClosed
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\TankFlow.Desktop") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "Feche o TankFlow antes de continuar." /SD IDOK
    Abort
  ${EndIf}
FunctionEnd
!macroend
!insertmacro DefineAppClosedCheck ""
!insertmacro DefineAppClosedCheck "un."

Function un.onInit
  SetRegView 64
  Call un.CheckAppClosed
FunctionEnd

Section "TankFlow"
  SetShellVarContext current
  SetOutPath "$INSTDIR\app"
  File /r "${PAYLOAD}/*"
  Delete "$INSTDIR\app\wwwroot\js\app.legacy.js"
  WriteUninstaller "$INSTDIR\Desinstalar.exe"
  CreateShortcut "$SMPROGRAMS\TankFlow.lnk" "$INSTDIR\app\TankFlow.exe" "" "$INSTDIR\app\TankFlow.exe" 0
  CreateShortcut "$DESKTOP\TankFlow.lnk" "$INSTDIR\app\TankFlow.exe" "" "$INSTDIR\app\TankFlow.exe" 0
  WriteRegStr HKCU "${UninstallKey}" "DisplayName" "TankFlow"
  WriteRegStr HKCU "${UninstallKey}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UninstallKey}" "UninstallString" '$\"$INSTDIR\Desinstalar.exe$\"'
  WriteRegStr HKCU "${UninstallKey}" "DisplayIcon" "$INSTDIR\app\TankFlow.exe"
  WriteRegStr HKCU "${UninstallKey}" "InstallLocation" "$INSTDIR"
  ; Refresh Windows shell associations after replacing the executable and shortcuts.
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  Delete "$SMPROGRAMS\TankFlow.lnk"
  Delete "$DESKTOP\TankFlow.lnk"
  RMDir /r "$INSTDIR\app"
  Delete "$INSTDIR\Desinstalar.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${UninstallKey}"
SectionEnd
