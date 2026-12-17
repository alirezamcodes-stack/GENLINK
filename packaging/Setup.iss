[Setup]
AppId=GENLINK.LAN.1
AppName=GENLINK
AppVersion=0.9.6
AppVerName=GENLINK 0.9.6
AppPublisher=GENLINK
AppPublisherURL=https://alirezamcodes-stack.github.io/GENLINK/
AppSupportURL=https://github.com/alirezamcodes-stack/GENLINK/issues
AppUpdatesURL=https://github.com/alirezamcodes-stack/GENLINK/releases
AppCopyright=Copyright (C) 2026 GENLINK (MIT License)
DefaultDirName={autopf}\GENLINK
DefaultGroupName=GENLINK
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\release
OutputBaseFilename=GENLINK-Setup
SetupIconFile=..\desktop\mark.ico
WizardImageFile=wizard-side-100.bmp,wizard-side-125.bmp,wizard-side-150.bmp,wizard-side-200.bmp
WizardSmallImageFile=wizard-small-100.bmp,wizard-small-125.bmp,wizard-small-150.bmp,wizard-small-200.bmp
WizardImageStretch=yes
WizardSizePercent=100,100
WizardResizable=no
UninstallDisplayIcon={app}\GENLINK.exe
UninstallDisplayName=GENLINK — Zero Hour Virtual LAN
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
ChangesAssociations=no
CloseApplications=force
CloseApplicationsFilter=GENLINK.exe,Genlink.Engine.exe,WARFYNX.exe,Warfynx.Engine.exe,cloudflared.exe
RestartApplications=no

[Files]
Source: "..\out\client\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,adapter.id"
Source: "..\redist\*"; DestDir: "{app}\components"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\docs\*"; DestDir: "{app}\docs"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\GENLINK"; Filename: "{app}\GENLINK.exe"; WorkingDir: "{app}"; Comment: "Zero Hour Private Virtual LAN"
Name: "{group}\Uninstall GENLINK"; Filename: "{uninstallexe}"
Name: "{autodesktop}\GENLINK"; Filename: "{app}\GENLINK.exe"; WorkingDir: "{app}"; Comment: "Zero Hour Private Virtual LAN"; Check: ShouldCreateDesktopIcon

[Run]
Filename: "{app}\GENLINK.exe"; Description: "Launch GENLINK"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallDelete]
Type: files; Name: "{app}\adapter.id"

[Code]
const
  // Tactical Esports Palette in Win32 COLORREF ($00BBGGRR)
  COL_BG        = $00160E0A; // #0A0E16 Deep Obsidian Canvas
  COL_HEADER    = $0019110D; // #0D1119 Titlebar & Footer Bar
  COL_CARD      = $00251812; // #121825 Elevated Card Surface
  COL_INSET     = $00130C08; // #080C13 Recessed Input Surface
  COL_BORDER    = $00473024; // #243047 Hairline Border
  COL_EMBER     = $003D8AFF; // #FF8A3D Generals Ember Gold
  COL_EMBER_RIM = $0070B8FF; // #FFB870 Ember Highlight Border
  COL_BTN       = $0034231B; // #1B2334 Secondary Button Fill
  COL_BTN_RIM   = $0050382C; // #2C3850 Secondary Border
  COL_EMERALD   = $0099D334; // #34D399 Emerald Ready
  COL_EMER_BG   = $00242A10; // #102A24 Emerald Pill Bg
  COL_EMER_RIM  = $0045521E; // #1E5245 Emerald Pill Border
  COL_TEXT      = $00FCF7F5; // #F5F7FC Titanium White
  COL_DIM       = $00BEA497; // #97A4BE Slate Dim
  COL_MUTED     = $008E7467; // #67748E Slate Muted
  COL_DARK_INK  = $00040C18; // #180C04 Ink on Ember CTA

  BM_CLICK = $00F5;
  DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
  DWMWA_USE_IMMERSIVE_DARK_MODE     = 20;
  DWMWA_WINDOW_CORNER_PREFERENCE    = 33;
  DWMWA_BORDER_COLOR                = 34;
  DWMWA_CAPTION_COLOR               = 35;
  DWMWA_TEXT_COLOR                  = 36;

type
  TStyledButton = record
    Border: TPanel;
    Fill: TPanel;
    Lbl: TLabel;
    Target: TNewButton;
    Primary: Boolean;
  end;

  TToggleSwitch = record
    TrackRim: TPanel;
    Track: TPanel;
    Knob: TPanel;
    Lbl: TLabel;
    Checked: Boolean;
  end;

var
  NewGuid: String;
  Committed: Boolean;
  CreateDesktopShortcut: Boolean;
  LaunchAfterInstall: Boolean;

  BtnNext, BtnBack, BtnCancel, BtnBrowse: TStyledButton;
  DesktopToggle, LaunchToggle: TToggleSwitch;
  ProgTrack, ProgTrackInner, ProgFill: TPanel;
  ProgPctLabel, InstStatusLbl, InstFileLbl: TLabel;
  UninstProgTrack, UninstProgInner, UninstProgFill: TPanel;
  UninstPctLabel: TLabel;

function DwmSetWindowAttribute(hwnd: HWND; dwAttribute: DWORD; var pvAttribute: DWORD; cbAttribute: DWORD): LongInt;
  external 'DwmSetWindowAttribute@dwmapi.dll stdcall delayload';

procedure ApplyDarkTitleBar(Handle: HWND);
var
  Val: DWORD;
begin
  try
    Val := 1;
    DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, Val, SizeOf(Val));
    DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, Val, SizeOf(Val));
    Val := COL_HEADER;
    DwmSetWindowAttribute(Handle, DWMWA_CAPTION_COLOR, Val, SizeOf(Val));
    Val := COL_TEXT;
    DwmSetWindowAttribute(Handle, DWMWA_TEXT_COLOR, Val, SizeOf(Val));
    Val := COL_BORDER;
    DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, Val, SizeOf(Val));
    Val := 2; // DWMWCP_ROUND on Windows 11
    DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, Val, SizeOf(Val));
  except
  end;
end;

function MakePanel(Parent: TWinControl; L, T, W, H: Integer; Bg: TColor): TPanel;
begin
  Result := TPanel.Create(Parent);
  Result.Parent := Parent;
  Result.Left := L;
  Result.Top := T;
  Result.Width := W;
  Result.Height := H;
  Result.BevelOuter := bvNone;
  Result.BevelInner := bvNone;
  Result.ParentBackground := False;
  Result.Color := Bg;
end;

function MakeCard(Parent: TWinControl; L, T, W, H: Integer; AccentCol: TColor): TPanel;
var
  Outer: TPanel;
begin
  Outer := MakePanel(Parent, L, T, W, H, COL_BORDER);
  Result := MakePanel(Outer, 1, 1, W - 2, H - 2, COL_CARD);
  if AccentCol <> COL_CARD then
    MakePanel(Result, 0, 0, ScaleX(3), Result.Height, AccentCol);
end;

function MakeLabel(Parent: TWinControl; L, T, W, H: Integer; Caption: String; Size: Integer; Col: TColor; Bold, Wrap: Boolean): TLabel;
begin
  Result := TLabel.Create(Parent);
  Result.Parent := Parent;
  Result.Left := L;
  Result.Top := T;
  Result.Width := W;
  Result.Height := H;
  Result.AutoSize := False;
  Result.Transparent := True;
  Result.ShowAccelChar := False;
  Result.WordWrap := Wrap;
  Result.Caption := Caption;
  Result.Font.Name := 'Segoe UI';
  Result.Font.Size := Size;
  Result.Font.Color := Col;
  if Bold then Result.Font.Style := [fsBold];
end;

procedure PaintStyledButton(var B: TStyledButton);
begin
  if B.Border = nil then Exit;
  if not B.Target.Enabled then begin
    B.Border.Color := COL_BORDER;
    B.Fill.Color := $001E1510;
    B.Lbl.Font.Color := COL_MUTED;
    B.Lbl.Cursor := crDefault;
    B.Fill.Cursor := crDefault;
    Exit;
  end;
  B.Lbl.Cursor := crHand;
  B.Fill.Cursor := crHand;
  if B.Primary then begin
    B.Border.Color := COL_EMBER_RIM;
    B.Fill.Color := COL_EMBER;
    B.Lbl.Font.Color := COL_DARK_INK;
  end else begin
    B.Border.Color := COL_BTN_RIM;
    B.Fill.Color := COL_BTN;
    B.Lbl.Font.Color := COL_TEXT;
  end;
end;

procedure OnStyledBtnClick(Sender: TObject);
var TagVal: LongInt;
begin
  TagVal := TControl(Sender).Tag;
  case TagVal of
    1: if BtnNext.Target.Enabled and BtnNext.Target.Visible then SendMessage(BtnNext.Target.Handle, BM_CLICK, 0, 0);
    2: if BtnBack.Target.Enabled and BtnBack.Target.Visible then SendMessage(BtnBack.Target.Handle, BM_CLICK, 0, 0);
    3: if BtnCancel.Target.Enabled and BtnCancel.Target.Visible then SendMessage(BtnCancel.Target.Handle, BM_CLICK, 0, 0);
    4: if BtnBrowse.Target.Enabled and BtnBrowse.Target.Visible then SendMessage(BtnBrowse.Target.Handle, BM_CLICK, 0, 0);
  end;
end;

procedure InitStyledButton(var B: TStyledButton; Parent: TWinControl; TargetBtn: TNewButton; L, T, W, H: Integer; Primary: Boolean; TagVal: LongInt);
begin
  B.Target := TargetBtn;
  B.Primary := Primary;
  B.Border := MakePanel(Parent, L, T, W, H, COL_BTN_RIM);
  B.Fill := MakePanel(B.Border, 1, 1, W - 2, H - 2, COL_BTN);
  B.Lbl := MakeLabel(B.Fill, 0, 0, W - 2, H - 2, '', 9, COL_TEXT, Primary, False);
  B.Lbl.Alignment := taCenter;
  B.Lbl.Layout := tlCenter;
  if Primary then B.Lbl.Font.Size := 10;
  B.Border.Tag := TagVal;
  B.Fill.Tag := TagVal;
  B.Lbl.Tag := TagVal;
  B.Fill.OnClick := @OnStyledBtnClick;
  B.Lbl.OnClick := @OnStyledBtnClick;
  PaintStyledButton(B);
end;

procedure PaintToggle(var Sw: TToggleSwitch);
var KnobSz, Pad: Integer;
begin
  Pad := ScaleX(2);
  KnobSz := Sw.Track.Height - Pad * 2;
  Sw.Knob.Width := KnobSz;
  Sw.Knob.Height := KnobSz;
  Sw.Knob.Top := Pad;
  if Sw.Checked then begin
    Sw.TrackRim.Color := COL_EMBER_RIM;
    Sw.Track.Color := COL_EMBER;
    Sw.Knob.Color := COL_DARK_INK;
    Sw.Knob.Left := Sw.Track.Width - KnobSz - Pad;
  end else begin
    Sw.TrackRim.Color := COL_BTN_RIM;
    Sw.Track.Color := COL_INSET;
    Sw.Knob.Color := COL_DIM;
    Sw.Knob.Left := Pad;
  end;
end;

procedure OnDesktopToggleClick(Sender: TObject);
begin
  DesktopToggle.Checked := not DesktopToggle.Checked;
  CreateDesktopShortcut := DesktopToggle.Checked;
  PaintToggle(DesktopToggle);
end;

procedure OnLaunchToggleClick(Sender: TObject);
begin
  LaunchToggle.Checked := not LaunchToggle.Checked;
  LaunchAfterInstall := LaunchToggle.Checked;
  PaintToggle(LaunchToggle);
  if WizardForm.RunList.Items.Count > 0 then
    WizardForm.RunList.Checked[0] := LaunchToggle.Checked;
end;

procedure InitToggle(var Sw: TToggleSwitch; Parent: TWinControl; L, T, LabelW: Integer; Text: String; Initial: Boolean; Handler: TNotifyEvent);
var TW, TH: Integer;
begin
  TW := ScaleX(36);
  TH := ScaleY(19);
  Sw.Checked := Initial;
  Sw.TrackRim := MakePanel(Parent, L, T, TW, TH, COL_EMBER_RIM);
  Sw.Track := MakePanel(Sw.TrackRim, 1, 1, TW - 2, TH - 2, COL_EMBER);
  Sw.Knob := MakePanel(Sw.Track, 2, 2, TH - 6, TH - 6, COL_DARK_INK);
  Sw.Lbl := MakeLabel(Parent, L + TW + ScaleX(11), T - ScaleY(1), LabelW, TH + ScaleY(2), Text, 9, COL_TEXT, False, False);
  Sw.Lbl.Layout := tlCenter;
  Sw.TrackRim.Cursor := crHand;
  Sw.Track.Cursor := crHand;
  Sw.Knob.Cursor := crHand;
  Sw.Lbl.Cursor := crHand;
  Sw.TrackRim.OnClick := Handler;
  Sw.Track.OnClick := Handler;
  Sw.Knob.OnClick := Handler;
  Sw.Lbl.OnClick := Handler;
  PaintToggle(Sw);
end;

function StripAccel(S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '&', '', True);
end;

procedure SyncWizardButtons(CurPageID: Integer);
begin
  BtnNext.Border.Visible := WizardForm.NextButton.Visible;
  BtnBack.Border.Visible := WizardForm.BackButton.Visible;
  BtnCancel.Border.Visible := WizardForm.CancelButton.Visible;

  if CurPageID = wpWelcome then
    BtnNext.Lbl.Caption := 'Continue  →'
  else if CurPageID = wpSelectDir then
    BtnNext.Lbl.Caption := 'Install GENLINK'
  else if CurPageID = wpFinished then
    BtnNext.Lbl.Caption := 'Finish'
  else
    BtnNext.Lbl.Caption := StripAccel(WizardForm.NextButton.Caption);

  BtnBack.Lbl.Caption := '←  Back';
  BtnCancel.Lbl.Caption := StripAccel(WizardForm.CancelButton.Caption);

  PaintStyledButton(BtnNext);
  PaintStyledButton(BtnBack);
  PaintStyledButton(BtnCancel);
end;

function ShouldCreateDesktopIcon: Boolean;
begin
  Result := CreateDesktopShortcut;
end;

procedure InitializeWizard;
var
  FooterBar, WCard, DirCard, DirEditWrap, DirEditInner, InstCard, FinBadge, FinBadgeInner, FinCard: TPanel;
  FinBadgeLbl: TLabel;
  FootH, HeaderH, SideW, RightL, RightW, BodyW, BtnH, BtnY: Integer;
begin
  CreateDesktopShortcut := True;
  LaunchAfterInstall := True;

  ApplyDarkTitleBar(WizardForm.Handle);

  // Explicit crisp DPI-scaled window geometry (avoids post-init WizardSizePercent drift)
  WizardForm.Caption := 'GENLINK 0.5.0 Setup';
  WizardForm.ClientWidth := ScaleX(640);
  WizardForm.ClientHeight := ScaleY(442);
  WizardForm.Color := COL_BG;
  WizardForm.Font.Name := 'Segoe UI';
  WizardForm.Font.Color := COL_TEXT;

  // Hide classic Win32 3D etched bevels
  WizardForm.Bevel.Visible := False;
  WizardForm.Bevel1.Visible := False;

  FootH := ScaleY(58);
  HeaderH := ScaleY(68);
  SideW := ScaleX(202); // Exact 164:314 ratio for 384px OuterNotebook height

  WizardForm.OuterNotebook.Left := 0;
  WizardForm.OuterNotebook.Top := 0;
  WizardForm.OuterNotebook.Width := WizardForm.ClientWidth;
  WizardForm.OuterNotebook.Height := WizardForm.ClientHeight - FootH;

  // Dark Obsidian canvas on all pages
  WizardForm.InnerPage.Color := COL_BG;
  WizardForm.WelcomePage.Color := COL_BG;
  WizardForm.SelectDirPage.Color := COL_BG;
  WizardForm.InstallingPage.Color := COL_BG;
  WizardForm.FinishedPage.Color := COL_BG;

  // Inner Page Header (MainPanel)
  WizardForm.MainPanel.Left := 0;
  WizardForm.MainPanel.Top := 0;
  WizardForm.MainPanel.Width := WizardForm.ClientWidth;
  WizardForm.MainPanel.Height := HeaderH;
  WizardForm.MainPanel.Color := COL_HEADER;

  MakePanel(WizardForm.MainPanel, 0, 0, WizardForm.MainPanel.Width, ScaleY(2), COL_EMBER);
  MakePanel(WizardForm.MainPanel, 0, HeaderH - 1, WizardForm.MainPanel.Width, 1, COL_BORDER);

  WizardForm.WizardSmallBitmapImage.BackColor := COL_HEADER;
  WizardForm.WizardSmallBitmapImage.Width := ScaleX(52);
  WizardForm.WizardSmallBitmapImage.Height := ScaleY(54);
  WizardForm.WizardSmallBitmapImage.Left := WizardForm.MainPanel.Width - WizardForm.WizardSmallBitmapImage.Width - ScaleX(18);
  WizardForm.WizardSmallBitmapImage.Top := (HeaderH - WizardForm.WizardSmallBitmapImage.Height) div 2 + 1;

  WizardForm.PageNameLabel.Left := ScaleX(24);
  WizardForm.PageNameLabel.Top := ScaleY(11);
  WizardForm.PageNameLabel.Width := WizardForm.WizardSmallBitmapImage.Left - ScaleX(36);
  WizardForm.PageNameLabel.Height := ScaleY(26);
  WizardForm.PageNameLabel.Font.Name := 'Segoe UI';
  WizardForm.PageNameLabel.Font.Size := 13;
  WizardForm.PageNameLabel.Font.Style := [fsBold];
  WizardForm.PageNameLabel.Font.Color := COL_TEXT;

  WizardForm.PageDescriptionLabel.Left := ScaleX(24);
  WizardForm.PageDescriptionLabel.Top := ScaleY(39);
  WizardForm.PageDescriptionLabel.Width := WizardForm.PageNameLabel.Width;
  WizardForm.PageDescriptionLabel.Height := ScaleY(20);
  WizardForm.PageDescriptionLabel.Font.Name := 'Segoe UI';
  WizardForm.PageDescriptionLabel.Font.Size := 9;
  WizardForm.PageDescriptionLabel.Font.Color := COL_DIM;

  // InnerNotebook sits cleanly below header with balanced 24px horizontal margins
  WizardForm.InnerNotebook.Left := ScaleX(24);
  WizardForm.InnerNotebook.Top := HeaderH + ScaleY(14);
  WizardForm.InnerNotebook.Width := WizardForm.ClientWidth - ScaleX(48);
  WizardForm.InnerNotebook.Height := WizardForm.OuterNotebook.Height - HeaderH - ScaleY(20);
  BodyW := WizardForm.InnerNotebook.Width;

  // Styled Dark Footer Bar
  FooterBar := MakePanel(WizardForm, 0, WizardForm.ClientHeight - FootH, WizardForm.ClientWidth, FootH, COL_HEADER);
  MakePanel(FooterBar, 0, 0, FooterBar.Width, 1, COL_BORDER);

  // Move original Win32 buttons off-screen (keep Visible/Enabled intact for Enter/Esc keys!)
  WizardForm.NextButton.Top := -200;
  WizardForm.BackButton.Top := -200;
  WizardForm.CancelButton.Top := -200;

  BtnH := ScaleY(36);
  BtnY := (FootH - BtnH) div 2;
  InitStyledButton(BtnNext,   FooterBar, WizardForm.NextButton,   FooterBar.Width - ScaleX(166), BtnY, ScaleX(142), BtnH, True,  1);
  InitStyledButton(BtnBack,   FooterBar, WizardForm.BackButton,   FooterBar.Width - ScaleX(272), BtnY, ScaleX(96),  BtnH, False, 2);
  InitStyledButton(BtnCancel, FooterBar, WizardForm.CancelButton, ScaleX(24),                    BtnY, ScaleX(90),  BtnH, False, 3);

  // ===================== PAGE 1: HERO WELCOME =====================
  WizardForm.WizardBitmapImage.Left := 0;
  WizardForm.WizardBitmapImage.Top := 0;
  WizardForm.WizardBitmapImage.Width := SideW;
  WizardForm.WizardBitmapImage.Height := WizardForm.OuterNotebook.Height;
  WizardForm.WelcomeLabel1.Visible := False;
  WizardForm.WelcomeLabel2.Visible := False;
  MakePanel(WizardForm.WelcomePage, SideW, 0, WizardForm.ClientWidth - SideW, ScaleY(2), COL_EMBER);

  RightL := SideW + ScaleX(26);
  RightW := WizardForm.ClientWidth - RightL - ScaleX(24);

  MakeLabel(WizardForm.WelcomePage, RightL, ScaleY(24), RightW, ScaleY(18),
    'ZERO HOUR VIRTUAL LAN  ·  v0.9.6', 8, COL_EMBER, True, False);
  MakeLabel(WizardForm.WelcomePage, RightL, ScaleY(46), RightW, ScaleY(32),
    'Welcome to GENLINK', 17, COL_TEXT, True, False);
  MakeLabel(WizardForm.WelcomePage, RightL, ScaleY(84), RightW, ScaleY(44),
    'Private encrypted LAN for C&C Generals: Zero Hour — engineered for high stability with zero port forwarding.',
    9, COL_DIM, False, True);

  WCard := MakeCard(WizardForm.WelcomePage, RightL, ScaleY(138), RightW, ScaleY(174), COL_EMBER);
  MakeLabel(WCard, ScaleX(18), ScaleY(14), WCard.Width - ScaleX(30), ScaleY(18),
    'WHAT SETUP CONFIGURES', 8, COL_EMBER, True, False);
  MakeLabel(WCard, ScaleX(18), ScaleY(42), WCard.Width - ScaleX(30), ScaleY(24),
    '▸  Microsoft-signed TAP-Windows6 adapter (GENLINK LAN)', 9, COL_TEXT, False, False);
  MakeLabel(WCard, ScaleX(18), ScaleY(76), WCard.Width - ScaleX(30), ScaleY(24),
    '▸  LAN broadcast priority (metric 1) & Zero Hour firewall', 9, COL_TEXT, False, False);
  MakeLabel(WCard, ScaleX(18), ScaleY(110), WCard.Width - ScaleX(30), ScaleY(24),
    '▸  Anti-packet-loss engine & 2.5s automatic relay failover', 9, COL_TEXT, False, False);
  MakeLabel(WCard, ScaleX(18), ScaleY(142), WCard.Width - ScaleX(30), ScaleY(18),
    '✓  Runs as standard user after setup · Safe Options.ini backup', 8, COL_EMERALD, False, False);

  MakeLabel(WizardForm.WelcomePage, RightL, ScaleY(330), RightW, ScaleY(28),
    'Open-source (MIT License)  ·  github.com/alirezamcodes-stack/GENLINK', 8, COL_MUTED, False, True);

  // ===================== PAGE 2: SELECT DIR & OPTIONS =====================
  WizardForm.SelectDirBitmapImage.Visible := False;
  WizardForm.SelectDirLabel.Visible := False;
  WizardForm.SelectDirBrowseLabel.Visible := False;
  WizardForm.DirBrowseButton.Top := -200;

  MakeLabel(WizardForm.SelectDirPage, 0, ScaleY(4), BodyW, ScaleY(20),
    'Destination folder', 9, COL_DIM, True, False);

  DirEditWrap := MakePanel(WizardForm.SelectDirPage, 0, ScaleY(28), BodyW - ScaleX(108), ScaleY(36), COL_BTN_RIM);
  DirEditInner := MakePanel(DirEditWrap, 1, 1, DirEditWrap.Width - 2, DirEditWrap.Height - 2, COL_INSET);
  WizardForm.DirEdit.Parent := DirEditInner;
  WizardForm.DirEdit.BorderStyle := bsNone;
  WizardForm.DirEdit.Color := COL_INSET;
  WizardForm.DirEdit.Font.Name := 'Segoe UI';
  WizardForm.DirEdit.Font.Size := 9;
  WizardForm.DirEdit.Font.Color := COL_TEXT;
  WizardForm.DirEdit.Left := ScaleX(10);
  WizardForm.DirEdit.Top := ScaleY(9);
  WizardForm.DirEdit.Width := DirEditInner.Width - ScaleX(20);
  WizardForm.DirEdit.Height := ScaleY(18);

  InitStyledButton(BtnBrowse, WizardForm.SelectDirPage, WizardForm.DirBrowseButton,
    BodyW - ScaleX(98), ScaleY(28), ScaleX(98), ScaleY(36), False, 4);
  BtnBrowse.Lbl.Caption := 'Browse...';

  WizardForm.DiskSpaceLabel.Left := 0;
  WizardForm.DiskSpaceLabel.Top := ScaleY(72);
  WizardForm.DiskSpaceLabel.Width := BodyW;
  WizardForm.DiskSpaceLabel.Font.Name := 'Segoe UI';
  WizardForm.DiskSpaceLabel.Font.Size := 8;
  WizardForm.DiskSpaceLabel.Font.Color := COL_MUTED;

  DirCard := MakeCard(WizardForm.SelectDirPage, 0, ScaleY(104), BodyW, ScaleY(156), COL_EMBER);
  MakeLabel(DirCard, ScaleX(18), ScaleY(14), DirCard.Width - ScaleX(30), ScaleY(18),
    'SHORTCUTS & NETWORK SETUP', 8, COL_EMBER, True, False);

  InitToggle(DesktopToggle, DirCard, ScaleX(18), ScaleY(44), DirCard.Width - ScaleX(78),
    'Create a Desktop shortcut for GENLINK', True, @OnDesktopToggleClick);

  MakeLabel(DirCard, ScaleX(18), ScaleY(82), DirCard.Width - ScaleX(30), ScaleY(22),
    '✓  Start Menu shortcuts & clean Uninstaller included', 9, COL_EMERALD, False, False);
  MakeLabel(DirCard, ScaleX(18), ScaleY(108), DirCard.Width - ScaleX(30), ScaleY(22),
    '✓  Scoped Windows Firewall rules (UDP 8086–8094 & ICMP on 10.214.73.0/28)', 9, COL_DIM, False, False);

  // ===================== PAGE 3: INSTALLING =====================
  WizardForm.StatusLabel.Visible := False;
  WizardForm.FilenameLabel.Visible := False;
  WizardForm.ProgressGauge.Top := -200;

  InstCard := MakeCard(WizardForm.InstallingPage, 0, ScaleY(24), BodyW, ScaleY(186), COL_EMBER);

  InstStatusLbl := MakeLabel(InstCard, ScaleX(20), ScaleY(22), InstCard.Width - ScaleX(108), ScaleY(26),
    'Installing GENLINK...', 11, COL_TEXT, True, False);
  ProgPctLabel := MakeLabel(InstCard, InstCard.Width - ScaleX(84), ScaleY(20), ScaleX(64), ScaleY(28),
    '0%', 13, COL_EMBER, True, False);
  ProgPctLabel.Alignment := taRightJustify;

  InstFileLbl := MakeLabel(InstCard, ScaleX(20), ScaleY(54), InstCard.Width - ScaleX(40), ScaleY(22),
    'Preparing files...', 9, COL_DIM, False, False);

  ProgTrack := MakePanel(InstCard, ScaleX(20), ScaleY(90), InstCard.Width - ScaleX(40), ScaleY(14), COL_BORDER);
  ProgTrackInner := MakePanel(ProgTrack, 1, 1, ProgTrack.Width - 2, ProgTrack.Height - 2, COL_INSET);
  ProgFill := MakePanel(ProgTrackInner, 0, 0, 0, ProgTrackInner.Height, COL_EMBER);

  MakeLabel(InstCard, ScaleX(20), ScaleY(124), InstCard.Width - ScaleX(40), ScaleY(38),
    'Setup will automatically stage the Microsoft-signed TAP-Windows6 driver and apply Zero Hour LAN broadcast priority.',
    8, COL_MUTED, False, True);

  // ===================== PAGE 4: FINISHED =====================
  WizardForm.WizardBitmapImage2.Left := 0;
  WizardForm.WizardBitmapImage2.Top := 0;
  WizardForm.WizardBitmapImage2.Width := SideW;
  WizardForm.WizardBitmapImage2.Height := WizardForm.OuterNotebook.Height;
  WizardForm.FinishedHeadingLabel.Visible := False;
  WizardForm.FinishedLabel.Visible := False;
  WizardForm.RunList.Top := -400;
  MakePanel(WizardForm.FinishedPage, SideW, 0, WizardForm.ClientWidth - SideW, ScaleY(2), COL_EMBER);

  FinBadge := MakePanel(WizardForm.FinishedPage, RightL, ScaleY(28), ScaleX(188), ScaleY(26), COL_EMER_RIM);
  FinBadgeInner := MakePanel(FinBadge, 1, 1, FinBadge.Width - 2, FinBadge.Height - 2, COL_EMER_BG);
  FinBadgeLbl := MakeLabel(FinBadgeInner, 0, 0, FinBadgeInner.Width, FinBadgeInner.Height, '✓  INSTALLATION COMPLETE', 8, COL_EMERALD, True, False);
  FinBadgeLbl.Alignment := taCenter;
  FinBadgeLbl.Layout := tlCenter;

  MakeLabel(WizardForm.FinishedPage, RightL, ScaleY(68), RightW, ScaleY(32),
    'GENLINK is Ready!', 17, COL_TEXT, True, False);
  MakeLabel(WizardForm.FinishedPage, RightL, ScaleY(108), RightW, ScaleY(58),
    'Your dedicated GENLINK LAN adapter, broadcast priority, and Windows Firewall rules are configured. Create or join a room, then launch Zero Hour.',
    9, COL_DIM, False, True);

  FinCard := MakeCard(WizardForm.FinishedPage, RightL, ScaleY(182), RightW, ScaleY(66), COL_EMERALD);
  InitToggle(LaunchToggle, FinCard, ScaleX(18), ScaleY(23), FinCard.Width - ScaleX(78),
    'Launch GENLINK right away', True, @OnLaunchToggleClick);

  MakeLabel(WizardForm.FinishedPage, RightL, ScaleY(270), RightW, ScaleY(32),
    'Tip: You can switch between English and فارسی anytime from the top bar.',
    8, COL_MUTED, False, True);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectDir then begin
    WizardForm.PageNameLabel.Caption := 'Install Location & Shortcuts';
    WizardForm.PageDescriptionLabel.Caption := 'Choose where GENLINK will be installed on your computer.';
  end else if CurPageID = wpInstalling then begin
    WizardForm.PageNameLabel.Caption := 'Installing GENLINK';
    WizardForm.PageDescriptionLabel.Caption := 'Extracting files and configuring your dedicated Zero Hour virtual LAN.';
  end else if CurPageID = wpFinished then begin
    if WizardForm.RunList.Items.Count > 0 then
      WizardForm.RunList.Checked[0] := LaunchToggle.Checked;
  end;
  SyncWizardButtons(CurPageID);
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Pct: Integer;
begin
  if MaxProgress > 0 then begin
    Pct := (CurProgress * 100) div MaxProgress;
    if Pct > 100 then Pct := 100;
    if Pct < 0 then Pct := 0;
    ProgPctLabel.Caption := IntToStr(Pct) + '%';
    ProgFill.Width := (ProgTrackInner.Width * Pct) div 100;
  end;
  if WizardForm.StatusLabel.Caption <> '' then
    InstStatusLbl.Caption := WizardForm.StatusLabel.Caption;
  if WizardForm.FilenameLabel.Caption <> '' then
    InstFileLbl.Caption := ExtractFileName(WizardForm.FilenameLabel.Caption);
end;

procedure InitializeUninstallProgressForm;
begin
  ApplyDarkTitleBar(UninstallProgressForm.Handle);
  UninstallProgressForm.Caption := 'Uninstall GENLINK';
  UninstallProgressForm.Color := COL_BG;
  UninstallProgressForm.Font.Name := 'Segoe UI';
  UninstallProgressForm.Font.Color := COL_TEXT;
  UninstallProgressForm.Bevel.Visible := False;
  UninstallProgressForm.Bevel1.Visible := False;
  UninstallProgressForm.MainPanel.Color := COL_HEADER;
  UninstallProgressForm.InnerPage.Color := COL_BG;
  UninstallProgressForm.PageNameLabel.Font.Color := COL_TEXT;
  UninstallProgressForm.PageDescriptionLabel.Font.Color := COL_DIM;
  UninstallProgressForm.StatusLabel.Font.Color := COL_TEXT;
  MakePanel(UninstallProgressForm.MainPanel, 0, 0, UninstallProgressForm.MainPanel.Width, ScaleY(2), COL_EMBER);
  MakePanel(UninstallProgressForm.MainPanel, 0, UninstallProgressForm.MainPanel.Height - 1, UninstallProgressForm.MainPanel.Width, 1, COL_BORDER);
  UninstallProgressForm.WizardSmallBitmapImage.BackColor := COL_HEADER;

  UninstallProgressForm.ProgressBar.Top := -200;
  UninstProgTrack := MakePanel(UninstallProgressForm.InnerPage,
    UninstallProgressForm.StatusLabel.Left,
    UninstallProgressForm.StatusLabel.Top + ScaleY(28),
    UninstallProgressForm.InnerPage.Width - UninstallProgressForm.StatusLabel.Left * 2,
    ScaleY(12), COL_BORDER);
  UninstProgInner := MakePanel(UninstProgTrack, 1, 1, UninstProgTrack.Width - 2, UninstProgTrack.Height - 2, COL_INSET);
  UninstProgFill := MakePanel(UninstProgInner, 0, 0, UninstProgInner.Width div 2, UninstProgInner.Height, COL_EMBER);
  UninstPctLabel := MakeLabel(UninstallProgressForm.InnerPage,
    UninstProgTrack.Left, UninstProgTrack.Top + ScaleY(20), UninstProgTrack.Width, ScaleY(20),
    'Removing GENLINK files, firewall rules, and TAP-Windows6 adapter...', 8, COL_DIM, False, True);
end;

// ===================== ADAPTER & NETWORK LOGIC =====================

function GuidOK(G: String): Boolean;
var I: Integer;
begin
  Result := False;
  if (Length(G) <> 38) or (Copy(G,1,1) <> '{') or (Copy(G,38,1) <> '}') then Exit;
  for I := 2 to 37 do
    if Pos(Copy(G,I,1),'0123456789ABCDEFabcdef-') = 0 then Exit;
  Result := True;
end;

function OwnedGuid: String;
var S: AnsiString;
begin
  Result := '';
  if LoadStringFromFile(ExpandConstant('{app}\adapter.id'),S) then
    if GuidOK(Trim(String(S))) then Result := Trim(String(S));
end;

function Tool: String;
begin
  Result := ExpandConstant('{app}\components\driver\tapctl.exe');
end;

function RemoveOwned(G: String): Boolean;
var R: Integer;
begin
  Result := True;
  if not GuidOK(G) then Exit;
  Result := Exec(Tool,'delete '+G,'',SW_HIDE,ewWaitUntilTerminated,R) and (R=0);
end;

procedure CleanupLegacyAdapters;
var R,I: Integer; Line, G: String; Capture: TExecOutput;
begin
  if ExecAndCaptureOutput(Tool,'list --hwid root\tap0901','',SW_HIDE,ewWaitUntilTerminated,R,Capture) then begin
    for I := 0 to GetArrayLength(Capture.StdOut)-1 do begin
      Line := Trim(Capture.StdOut[I]);
      if Pos('WARFYNX LAN', Uppercase(Line)) > 0 then begin
        G := Copy(Line, 1, 38);
        if GuidOK(G) then
          Exec(Tool, 'delete ' + G, '', SW_HIDE, ewWaitUntilTerminated, R);
      end;
    end;
  end;
end;

procedure InstallAdapter;
var R,I: Integer; S, Line, G: String; Capture: TExecOutput;
begin
  if InstStatusLbl <> nil then begin
    InstStatusLbl.Caption := 'Checking & staging signed TAP-Windows6 driver...';
    InstFileLbl.Caption := 'GENLINK LAN virtual Ethernet adapter';
    ProgPctLabel.Caption := '92%';
    ProgFill.Width := (ProgTrackInner.Width * 92) div 100;
    WizardForm.Update;
  end;
  // Remove any legacy WARFYNX LAN adapter so 10.214.73.0/28 never overlaps after upgrade.
  CleanupLegacyAdapters;
  S := OwnedGuid;
  if ExecAndCaptureOutput(Tool,'list --hwid root\tap0901','',SW_HIDE,ewWaitUntilTerminated,R,Capture) then begin
    if S <> '' then begin
      for I := 0 to GetArrayLength(Capture.StdOut)-1 do
        if CompareText(Copy(Capture.StdOut[I],1,38),S)=0 then Exit;
    end;
    // If a GENLINK LAN adapter already exists (e.g. reinstall), adopt it cleanly.
    for I := 0 to GetArrayLength(Capture.StdOut)-1 do begin
      Line := Trim(Capture.StdOut[I]);
      if Pos('GENLINK LAN', Uppercase(Line)) > 0 then begin
        G := Copy(Line, 1, 38);
        if GuidOK(G) then begin
          SaveStringToFile(ExpandConstant('{app}\adapter.id'),AnsiString(G),False);
          Exit;
        end;
      end;
    end;
  end;
  if not Exec(ExpandConstant('{sys}\pnputil.exe'),'/add-driver "'+ExpandConstant('{app}\components\driver\OemVista.inf')+'"','',SW_HIDE,ewWaitUntilTerminated,R) or (R<>0) then
    RaiseException('Windows could not stage the signed TAP driver. Code '+IntToStr(R));
  if not ExecAndCaptureOutput(Tool,'create --name "GENLINK LAN" --hwid root\tap0901','',SW_HIDE,ewWaitUntilTerminated,R,Capture) or (R<>0) then
    RaiseException('Could not create the dedicated adapter. Check for an existing adapter named GENLINK LAN. Code '+IntToStr(R));
  for I := 0 to GetArrayLength(Capture.StdOut)-1 do begin
    S := Copy(Capture.StdOut[I],1,38);
    if GuidOK(S) then NewGuid := S;
  end;
  if NewGuid='' then RaiseException('Missing adapter identifier. Check Network Connections.');
  if not SaveStringToFile(ExpandConstant('{app}\adapter.id'),AnsiString(NewGuid),False) then
    RaiseException('Cannot save the adapter identifier.');
end;

procedure ConfigureNetworkRules;
var R: Integer; Netsh, EngineExe: String;
begin
  if InstStatusLbl <> nil then begin
    InstStatusLbl.Caption := 'Configuring broadcast priority & Windows Firewall...';
    InstFileLbl.Caption := 'Metric 1  ·  UDP 8086–8094  ·  ICMP';
    ProgPctLabel.Caption := '98%';
    ProgFill.Width := (ProgTrackInner.Width * 98) div 100;
    WizardForm.Update;
  end;
  Netsh := ExpandConstant('{sys}\netsh.exe');
  EngineExe := ExpandConstant('{app}\Genlink.Engine.exe');
  Exec(Netsh,'advfirewall firewall delete rule name="WARFYNX LAN Engine"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="WARFYNX LAN Game UDP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="WARFYNX LAN Game ICMP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="WARFYNX LAN Generals"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="WARFYNX LAN GameDat"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'interface ipv4 set interface interface="GENLINK LAN" metric=1','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Engine"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall add rule name="GENLINK LAN Engine" dir=in action=allow program="'+EngineExe+'" enable=yes profile=any','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Game UDP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall add rule name="GENLINK LAN Game UDP" dir=in action=allow protocol=UDP localport=8086-8094 remoteip=10.214.73.0/28 enable=yes profile=any','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Game ICMP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall add rule name="GENLINK LAN Game ICMP" dir=in action=allow protocol=icmpv4:8,any remoteip=10.214.73.0/28 enable=yes profile=any','',SW_HIDE,ewWaitUntilTerminated,R);
  if InstStatusLbl <> nil then begin
    ProgPctLabel.Caption := '100%';
    ProgFill.Width := ProgTrackInner.Width;
    WizardForm.Update;
  end;
end;

procedure RemoveNetworkRules;
var R: Integer; Netsh: String;
begin
  Netsh := ExpandConstant('{sys}\netsh.exe');
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Engine"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Game UDP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Game ICMP"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN Generals"','',SW_HIDE,ewWaitUntilTerminated,R);
  Exec(Netsh,'advfirewall firewall delete rule name="GENLINK LAN GameDat"','',SW_HIDE,ewWaitUntilTerminated,R);
end;

procedure StopRunningProcesses;
var R: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'),'/F /IM Genlink.Engine.exe /IM GENLINK.exe /IM Warfynx.Engine.exe /IM WARFYNX.exe /IM cloudflared.exe','',SW_HIDE,ewWaitUntilTerminated,R);
  Sleep(500);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var R: Integer;
begin
  if CurStep=ssInstall then StopRunningProcesses;
  if CurStep=ssPostInstall then begin
    InstallAdapter;
    ConfigureNetworkRules;
  end;
  if CurStep=ssDone then begin
    Committed:=True;
    if Pos('/RELAUNCH', Uppercase(GetCmdTail)) > 0 then
      ExecAsOriginalUser(ExpandConstant('{app}\GENLINK.exe'), '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, R);
  end;
end;

procedure DeinitializeSetup;
begin
  if not Committed and (NewGuid<>'') then RemoveOwned(NewGuid);
end;

procedure CurUninstallStepChanged(CurUninstallStep:TUninstallStep);
begin
  if CurUninstallStep=usUninstall then begin
    StopRunningProcesses;
    RemoveNetworkRules;
    if not RemoveOwned(OwnedGuid) then
      SuppressibleMsgBox('Could not remove the GENLINK LAN device. Check Device Manager before reinstalling.',mbError,MB_OK,IDOK);
    if UninstProgFill <> nil then
      UninstProgFill.Width := UninstProgInner.Width;
  end;
  if CurUninstallStep=usPostUninstall then begin
    if not UninstallSilent then begin
      if MsgBox('Do you also want to remove saved GENLINK settings from AppData?',mbConfirmation,MB_YESNO)=IDYES then
        DelTree(ExpandConstant('{localappdata}\GENLINK'),True,True,True);
    end;
  end;
end;
