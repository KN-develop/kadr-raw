#define AppVersionFull GetVersionNumbersString(AddBackslash(SourcePath) + "..\build\KadrRAW.exe")
#define AppVersionShort RemoveFileExt(AppVersionFull)

[Setup]
AppId=KadrRAW
AppName=Kadr RAW
AppVersion={#AppVersionShort}
AppPublisher=Николай Иванов
VersionInfoVersion={#AppVersionFull}
VersionInfoProductName=Kadr RAW
VersionInfoDescription=Kadr RAW Setup
DefaultDirName={autopf}\Kadr RAW
UsePreviousAppDir=yes
UsePreviousTasks=yes
DisableDirPage=auto
AlwaysShowDirOnReadyPage=yes
AppendDefaultDirName=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\KadrRawDesktop
SetupMutex=Global\KadrRawSetup
CloseApplications=no
RestartApplications=no
WizardStyle=modern
SetupIconFile=..\src\Kadr.ico
UninstallDisplayIcon={app}\KadrRAW.exe
OutputDir=..\dist
OutputBaseFilename=KadrRAW-Setup-x64
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Messages]
ru.ConfirmUninstall=Удалить %1?
en.ConfirmUninstall=Remove %1?

[CustomMessages]
ru.Framework=Для запуска Kadr RAW требуется .NET Framework 4.8 или более поздняя версия.
en.Framework=Kadr RAW requires .NET Framework 4.8 or later.
ru.OtherFiles=В этой папке есть одноимённые файлы. Выберите отдельную папку для Kadr RAW.
en.OtherFiles=This folder contains files with conflicting names. Choose a separate folder for Kadr RAW.
ru.Update=Обновить
en.Update=Update
ru.UpdateInfo=Kadr RAW будет обновлён с версии %1 до %2. Настройки, рецепты и метки сохранятся.
en.UpdateInfo=Kadr RAW will be updated from %1 to %2. Settings, recipes and labels will be preserved.
ru.Repair=Переустановить
en.Repair=Reinstall
ru.RepairInfo=Версия %1 уже установлена. Вы можете переустановить программу, сохранив свои данные.
en.RepairInfo=Version %1 is already installed. You can reinstall the app and keep your data.
ru.NewerVersion=Установлена более новая версия Kadr RAW (%1). Обновление до %2 отменено.
en.NewerVersion=A newer version of Kadr RAW (%1) is installed. The update to %2 was cancelled.
ru.UpdateFolder=Для обновления Kadr RAW используйте папку прежней установки %1.
en.UpdateFolder=To update Kadr RAW, use its existing installation folder %1.
ru.RemoveTitle=Удаление Kadr RAW
en.RemoveTitle=Uninstall Kadr RAW
ru.RemovePrompt=Какие данные удалить вместе с программой?
en.RemovePrompt=Which data should be removed with the application?
ru.RemoveSettings=Удалить настройки программы
en.RemoveSettings=Delete application settings
ru.RemovePresets=Удалить сохранённые рецепты (пресеты)
en.RemovePresets=Delete saved recipes (presets)
ru.PresetWarningTitle=Удалить все сохранённые рецепты?
en.PresetWarningTitle=Delete all saved recipes?
ru.PresetWarning=При удалении Kadr RAW вы потеряете всю библиотеку рецептов и её предыдущую версию. Это действие необратимо. Вы уверены, что хотите удалить рецепты?
en.PresetWarning=Uninstalling Kadr RAW will delete your entire recipe library and its previous version. This cannot be undone. Are you sure you want to delete your recipes?
ru.KeepRecipes=Нет, сохранить
en.KeepRecipes=No, keep recipes
ru.ConfirmDelete=Да, удалить
en.ConfirmDelete=Yes, delete
ru.RemoveNote=Оставьте оба пункта пустыми, чтобы сохранить всё для повторной установки. Снимки, метки, кадрирование, экспорт и архивы сохранятся в любом случае.
en.RemoveNote=Leave both boxes unchecked to keep all data for reinstallation. Photos, labels, crops, exports and archives are always kept.
ru.RemoveError=Не удалось удалить файл или папку. Проверьте путь %1
en.RemoveError=Could not remove the file or folder. Check the path %1

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\build\KadrRAW.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.en.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[INI]
; Only machine installations use a data folder in each user's profile.
Filename: "{app}\KadrRAW.installed.ini"; Section: "Setup"; Key: "Version"; String: "{#AppVersionShort}"; Check: IsAdminInstallMode

[UninstallDelete]
Type: files; Name: "{app}\KadrRAW.installed.ini"; Check: IsAdminInstallMode

[Icons]
Name: "{autoprograms}\Kadr RAW"; Filename: "{app}\KadrRAW.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Kadr RAW"; Filename: "{app}\KadrRAW.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\KadrRAW.exe"; Description: "{cm:LaunchProgram,Kadr RAW}"; WorkingDir: "{app}"; Flags: postinstall runasoriginaluser nowait skipifsilent

[Code]
var
  DeleteSettings, DeletePresets, PresetsConfirmed: Boolean;
  PreviousFolder, PreviousVersion: String;
  VersionOrder: Integer;

function ReadInstallation: Boolean;
var
  Old, New: Int64;
  Exe: String;
begin
  Result := False;
  PreviousFolder := '';
  if not RegQueryStringValue(HKA, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\KadrRAW_is1',
    'InstallLocation', PreviousFolder) or (PreviousFolder = '') then Exit;
  PreviousFolder := RemoveBackslashUnlessRoot(PreviousFolder);
  Exe := AddBackslash(PreviousFolder) + 'KadrRAW.exe';
  if not GetPackedVersion(Exe, Old) or not StrToVersion('{#AppVersionFull}', New) then Exit;
  PreviousVersion := ChangeFileExt(VersionToStr(Old), '');
  VersionOrder := ComparePackedVersion(Old, New);
  Result := True;
end;

function InitializeSetup: Boolean;
begin
  Result := IsDotNetInstalled(net48, 0);
  if not Result then begin
    SuppressibleMsgBox(CustomMessage('Framework'), mbCriticalError, MB_OK, IDOK);
    Exit;
  end;
  if ReadInstallation and (VersionOrder > 0) then begin
    SuppressibleMsgBox(FmtMessage(CustomMessage('NewerVersion'), [PreviousVersion, '{#AppVersionShort}']),
      mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpReady) or (PreviousVersion = '') then Exit;
  if VersionOrder < 0 then begin
    WizardForm.ReadyLabel.Caption :=
      FmtMessage(CustomMessage('UpdateInfo'), [PreviousVersion, '{#AppVersionShort}']);
    WizardForm.NextButton.Caption := CustomMessage('Update');
  end else begin
    WizardForm.ReadyLabel.Caption := FmtMessage(CustomMessage('RepairInfo'), [PreviousVersion]);
    WizardForm.NextButton.Caption := CustomMessage('Repair');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
begin
  Result := '';
  Folder := AddBackslash(WizardDirValue);
  { Only upgrade the registered copy in this installation mode, never a ZIP. }
  if PreviousFolder <> '' then begin
    if CompareText(Folder, AddBackslash(PreviousFolder)) <> 0 then
      Result := FmtMessage(CustomMessage('UpdateFolder'), [PreviousFolder])
    else if FileExists(Folder + 'KadrRAW.exe') and
      ((PreviousVersion = '') or (IsAdminInstallMode <> FileExists(Folder + 'KadrRAW.installed.ini'))) then
      Result := CustomMessage('OtherFiles');
  end else if FileExists(Folder + 'KadrRAW.exe') or
    FileExists(Folder + 'README.md') or FileExists(Folder + 'README.en.md') or
    FileExists(Folder + 'LICENSE.txt') or FileExists(Folder + 'KadrRAW.installed.ini') then
    Result := CustomMessage('OtherFiles');
end;

function AddChoice(Form: TSetupForm; Y: Integer; const Text: String): TNewCheckBox;
begin
  Result := TNewCheckBox.Create(Form);
  Result.Parent := Form;
  Result.SetBounds(ScaleX(20), ScaleY(Y), Form.ClientWidth - ScaleX(40), ScaleY(22));
  Result.Caption := Text;
  Result.Checked := False;
end;

function AddText(Form: TSetupForm; Y, H: Integer; const Text: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(Form);
  Result.Parent := Form;
  Result.AutoSize := False;
  Result.SetBounds(ScaleX(20), ScaleY(Y), Form.ClientWidth - ScaleX(40), ScaleY(H));
  Result.WordWrap := True;
  Result.Caption := Text;
end;

function AddButton(Form: TSetupForm; Offset, W: Integer; const Text: String;
  Response: Integer): TNewButton;
begin
  Result := TNewButton.Create(Form);
  Result.Parent := Form;
  Result.SetBounds(Form.ClientWidth - ScaleX(Offset), Form.ClientHeight - ScaleY(42),
    ScaleX(W), ScaleY(26));
  Result.Caption := Text;
  Result.ModalResult := Response;
end;

function ConfirmRecipeDeletion: Boolean;
var
  Form: TSetupForm;
  Keep: TNewButton;
  Heading: TNewStaticText;
begin
  Form := CreateCustomForm(448, 172, True, True);
  try
    Form.Caption := CustomMessage('PresetWarningTitle');
    Heading := AddText(Form, 18, 24, CustomMessage('PresetWarningTitle'));
    Heading.Font.Style := [fsBold];
    AddText(Form, 50, 72, CustomMessage('PresetWarning'));
    AddButton(Form, 288, 130, CustomMessage('ConfirmDelete'), mrYes);
    Keep := AddButton(Form, 150, 130, CustomMessage('KeepRecipes'), mrCancel);
    Keep.Default := True;
    Keep.Cancel := True;
    Form.ActiveControl := Keep;
    Result := Form.ShowModal = mrYes;
  finally
    Form.Free;
  end;
end;

procedure RecipesClick(Sender: TObject);
var
  Choice: TNewCheckBox;
begin
  Choice := TNewCheckBox(Sender);
  PresetsConfirmed := False;
  if Choice.Checked then begin
    PresetsConfirmed := ConfirmRecipeDeletion;
    if not PresetsConfirmed then Choice.Checked := False;
  end;
end;

function InitializeUninstall: Boolean;
var
  Form: TSetupForm;
  Prompt: TNewStaticText;
  Settings, Presets: TNewCheckBox;
  Next, Cancel: TNewButton;
begin
  DeleteSettings := False;
  DeletePresets := False;
  PresetsConfirmed := False;
  Result := True;
  { An elevated uninstaller must never modify individual users' profiles. }
  if IsAdminInstallMode or UninstallSilent then Exit;

  Form := CreateCustomForm(448, 232, True, True);
  try
    Form.Caption := CustomMessage('RemoveTitle');
    Prompt := AddText(Form, 18, 24, CustomMessage('RemovePrompt'));
    Prompt.Font.Style := [fsBold];

    Settings := AddChoice(Form, 48, CustomMessage('RemoveSettings'));
    Presets := AddChoice(Form, 77, CustomMessage('RemovePresets'));
    Presets.OnClick := @RecipesClick;
    AddText(Form, 114, 66, CustomMessage('RemoveNote'));

    Next := AddButton(Form, 208, 90, SetupMessage(msgButtonNext), mrOk);
    Next.Default := True;
    Cancel := AddButton(Form, 110, 90, SetupMessage(msgButtonCancel), mrCancel);
    Cancel.Cancel := True;

    Result := Form.ShowModal = mrOk;
    if Result then begin
      DeleteSettings := Settings.Checked;
      DeletePresets := Presets.Checked and PresetsConfirmed;
    end;
  finally
    Form.Free;
  end;
end;

procedure RemoveDataFile(const Path: String);
begin
  if FileExists(Path) and not DeleteFile(Path) then
    SuppressibleMsgBox(FmtMessage(CustomMessage('RemoveError'), [Path]), mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
  Info: TFindRec;
begin
  { Never delete data when the confirmation is cancelled or in silent mode. }
  if (CurUninstallStep <> usPostUninstall) or not (DeleteSettings or DeletePresets) then Exit;
  Data := ExpandConstant('{app}\data');
  if not FindFirst(Data, Info) then Exit;
  try
    { Refuse to follow a directory junction or symlink outside this installation. }
    if (Info.Attributes and $400) <> 0 then begin
      SuppressibleMsgBox(FmtMessage(CustomMessage('RemoveError'), [Data]), mbError, MB_OK, IDOK);
      Exit;
    end;
  finally
    FindClose(Info);
  end;
  if DeleteSettings then begin
    RemoveDataFile(Data + '\workspace.json');
    RemoveDataFile(Data + '\workspace.json.bak');
  end;
  if DeletePresets then begin
    RemoveDataFile(Data + '\presets.json');
    RemoveDataFile(Data + '\presets.json.bak');
  end;
  RemoveDir(Data);  { Only if empty. }
end;
