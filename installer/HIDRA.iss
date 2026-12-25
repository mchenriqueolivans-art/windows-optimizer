; Setup.exe de clique único do HIDRA Optimizer (pedido do dono, 11 Dez 2026).
; É só um embrulho: extrai os arquivos publicados numa pasta temporária e chama o nosso
; instalador de verdade (HIDRA.exe --install --quiet), que já é testado e trata a segurança
; (lançador R5, pastas protegidas, tarefa de restauração, entrada em "Adicionar ou remover programas").
; Por isso: CreateAppDir=no e Uninstallable=no — o app cria a pasta, a entrada e o próprio desinstalador.
;
; Gerado por installer\build-installer.ps1, que passa estes valores:
;   Version   = versão (ex.: 1.1.0)
;   DistDir   = pasta publicada (HIDRA.exe + HIDRA.Core.exe + DLLs)
;   OutDir    = onde o Setup.exe é gravado
;   IconFile  = ícone do Setup (Assets\app.ico)
;   LicenseFile = texto mostrado na tela de licença

#ifndef Version
  #define Version "0.0.0"
#endif
#ifndef DistDir
  #error "Passe /DDistDir=<pasta publicada>"
#endif
#ifndef OutDir
  #define OutDir "."
#endif

#define MyAppName "HIDRA Optimizer"
#define MyPublisher "BLACK HOLE"

[Setup]
; AppId fixo: é como o Windows reconhece que é o mesmo produto numa reinstalação. NÃO mudar.
AppId={{8F3C7A62-5D41-4E9B-9A2F-1B6C0D3E8A77}
AppName={#MyAppName}
AppVersion={#Version}
AppVerName={#MyAppName} {#Version}
AppPublisher={#MyPublisher}
AppPublisherURL=https://blackholecup.com.br
AppSupportURL=https://blackholecup.com.br
VersionInfoVersion={#Version}
VersionInfoCompany={#MyPublisher}
VersionInfoProductName={#MyAppName}
WizardStyle=modern
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
CreateAppDir=no
Uninstallable=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutDir}
OutputBaseFilename=HIDRA-Setup-{#Version}
Compression=lzma2/max
SolidCompression=yes
#ifdef IconFile
SetupIconFile={#IconFile}
#endif
#ifdef LicenseFile
LicenseFile={#LicenseFile}
#endif

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Files]
; Tudo o que foi publicado vai para uma pasta temporária; o nosso instalador copia o que precisa
; para Arquivos de Programas e a pasta temporária é apagada sozinha ao fim.
Source: "{#DistDir}\*"; DestDir: "{tmp}\HIDRA-setup"; Flags: recursesubdirs ignoreversion

[Run]
; Abrir o HIDRA ao terminar (o app já está em Arquivos de Programas\HIDRA). Desmarcado por padrão.
; shellexec: o HIDRA.exe pede administrador; abrir via shell faz o UAC aparecer (sem isso dá erro 740).
Filename: "{commonpf}\HIDRA\HIDRA.exe"; Description: "Abrir o HIDRA Optimizer agora"; Flags: postinstall nowait skipifsilent unchecked shellexec

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Launcher: String;
begin
  if CurStep = ssPostInstall then
  begin
    // Chama o nosso instalador de verdade. O HIDRA.exe é o lançador (pede administrador e repassa
    // os argumentos ao núcleo); como o Setup já roda elevado, não aparece outro pedido de administrador.
    Launcher := ExpandConstant('{tmp}\HIDRA-setup\HIDRA.exe');
    if not Exec(Launcher, '--install --quiet', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      MsgBox('Não foi possível iniciar a instalação do HIDRA Optimizer.', mbCriticalError, MB_OK);
      Abort;
    end;
    if ResultCode <> 0 then
    begin
      MsgBox('A instalação do HIDRA Optimizer não foi concluída (código ' + IntToStr(ResultCode) + ').' + #13#10 +
             'Nada do Windows foi alterado.', mbCriticalError, MB_OK);
      Abort;
    end;
  end;
end;
