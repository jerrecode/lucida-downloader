Unicode true
Name "lucida-downloader"
OutFile "../dist/lucida-downloader-1.0.0-win-x64-setup.exe"
Icon "icon.ico"
UninstallIcon "icon.ico"
InstallDir "$LOCALAPPDATA\Programs\lucida-downloader"
RequestExecutionLevel user
SetCompressor zlib
!define REG "Software\Microsoft\Windows\CurrentVersion\Uninstall\lucida-downloader"
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles
Section
 SetOutPath "$INSTDIR"
 File /r "../dist/win/*"
 WriteUninstaller "$INSTDIR\Uninstall.exe"
 CreateShortcut "$SMPROGRAMS\lucida-downloader.lnk" "$INSTDIR\lucida-downloader.exe"
 WriteRegStr HKCU "${REG}" "DisplayName" "lucida-downloader"
 WriteRegStr HKCU "${REG}" "DisplayVersion" "1.0.0"
 WriteRegStr HKCU "${REG}" "DisplayIcon" "$INSTDIR\lucida-downloader.exe"
 WriteRegStr HKCU "${REG}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
SectionEnd
Section "Uninstall"
 Delete "$SMPROGRAMS\lucida-downloader.lnk"
 !include "../dist/remove.nsh"
 Delete "$INSTDIR\Uninstall.exe"
 RMDir "$INSTDIR"
 DeleteRegKey HKCU "${REG}"
SectionEnd
