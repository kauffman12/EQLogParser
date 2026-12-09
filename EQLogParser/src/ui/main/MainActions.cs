using FontAwesome5;
using log4net;
using log4net.Appender;
using Syncfusion.Windows.Tools.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EQLogParser
{
  internal static partial class MainActions
  {
    internal static event Action<string, bool> EventsLogLoadingComplete;
    internal static event Action EventsFightSelectionSettled;
    internal static event Action<DerivedSnapshot> EventsFightSnapshotChanged;
    internal static event Action<string> EventsChartOpened;
    internal static event Action<string> EventsDamageSummaryOptionsChanged;
    internal static event Action<string> EventsHealingSummaryOptionsChanged;
    internal static event Action<WindowState> EventsWindowStateChanged;
    internal static event Action<PlayerStatsSelectionChangedEventArgs> EventsDamageSelectionChanged;
    internal static event Action<PlayerStatsSelectionChangedEventArgs> EventsHealingSelectionChanged;
    internal static event Action<PlayerStatsSelectionChangedEventArgs> EventsTankingSelectionChanged;
    internal static readonly HttpClient TheHttpClient = new();
    internal static readonly WebhookDispatchQueue DiscordWebhooks = new(new DiscordWebhookSender(TheHttpClient));

    /*
     * The class list every class dropdown offers — here, in the Identity Table's cell editor, and in the summary panes' menus.
     * It is a plain List that is FILLED ONCE at startup (InitClassList) and then only read: the collections this file used to
     * carry beside it (Verified Players, Verified Pets, Pet Owners) were UI-side copies of identity state, sorted one insert per
     * registry sighting on the UI thread, and they went stale the moment a verdict moved. The identity pane's census is the list now.
     */
    public static readonly List<string> ClassList = [];
    private static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod()?.DeclaringType);
    private static bool _isDone;
    private static bool _raidReportExporting;
    private static MainWindow _mainWindow;

    static MainActions()
    {
      DiscordWebhooks.EventsSendFailed += error =>
        Log.Error($"Discord webhook failed for trigger '{error.Source.Name}': {error.Message}");
    }

    internal static void AddAndCopyDamageParse(CombinedStats combined, List<PlayerStats> selected) => _mainWindow?.AddAndCopyDamageParse(combined, selected);
    internal static void AddAndCopyTankParse(CombinedStats combined, List<PlayerStats> selected) => _mainWindow?.AddAndCopyTankParse(combined, selected);
    internal static void CopyToEqClick(string label) => _mainWindow?.CopyToEqClick(label);
    internal static void ClearAllFights() => _mainWindow?.ClearAllFights();
    internal static void CloseDamageOverlay(bool reopen, DamageOverlayWindow expected = null) =>
      _mainWindow?.CloseDamageOverlay(reopen, expected);
    internal static void DamageOverlayClosed(DamageOverlayWindow window) => _mainWindow?.DamageOverlayClosed(window);
    internal static List<Fight> GetFights(bool selected) => _mainWindow?.GetFights(selected) ?? [];

    // The scoped variant the death viewer wants - see MainWindow.GetFightsOverlapping for the rule.
    internal static List<Fight> GetFightsOverlapping(double fromT, double toT) =>
      _mainWindow?.GetFightsOverlapping(fromT, toT) ?? [];

    // Rows and the snapshot that owns their fact table, for the tables built from facts (see FightTable.GetStatRows).
    internal static (DerivedSnapshot Snapshot, IReadOnlyList<DerivedFight> Rows) GetNpcStatRows(bool selected) =>
      _mainWindow?.GetNpcStatRows(selected) ?? (null, []);
    internal static void FireChartOpened(string name) => EventsChartOpened?.Invoke(name);
    internal static void FireDamageSelectionChanged(PlayerStatsSelectionChangedEventArgs args) => EventsDamageSelectionChanged?.Invoke(args);
    internal static void FireTankingSelectionChanged(PlayerStatsSelectionChangedEventArgs args) => EventsTankingSelectionChanged?.Invoke(args);
    internal static void FireHealingSelectionChanged(PlayerStatsSelectionChangedEventArgs args) => EventsHealingSelectionChanged?.Invoke(args);
    internal static void FireWindowStateChanged(WindowState state) => EventsWindowStateChanged?.Invoke(state);
    internal static void FireLogLoadingEvent(string log, bool open) => EventsLogLoadingComplete?.Invoke(log, open);

    // Plain notification for fact-backed panes; do not materialize legacy Fight records merely to announce a selection.
    internal static void FireFightSelectionSettled()
    {
      if (EventsFightSelectionSettled is not { } handlers) return;
      foreach (Action handler in handlers.GetInvocationList())
      {
        ThreadBoundary.Guard("fight selection subscriber", handler);
      }
    }

    // Raised on the dispatcher AFTER FightTable has applied both rows and selection; null clears the capture.
    internal static void FireFightSnapshotChanged(DerivedSnapshot snapshot)
    {
      if (EventsFightSnapshotChanged is not { } handlers) return;
      foreach (Action<DerivedSnapshot> handler in handlers.GetInvocationList())
      {
        ThreadBoundary.Guard("fight snapshot subscriber", () => handler(snapshot));
      }
    }

    internal static void ShowTriggersEnabled(bool show) => _mainWindow?.ShowTriggersEnabled(show);
    internal static DockingManager GetDockSite() => _mainWindow.dockSite;
    internal static Window GetOwner() => _mainWindow;

    internal static void SetMainWindow(MainWindow main)
    {
      _mainWindow = main;

      // init theme and fonts through ThemeConfig
      ThemeConfig.Init(main);
    }

    internal static void UpdateStatus(string text)
    {
      if (!_isDone)
      {
        ConfigUtil.InvokeEventsLoadingText(text);
      }

      if (text == "Done")
      {
        _isDone = true;
      }

      // allow splash screen to update
      Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    internal static void AddDocumentWindows(DockingManager dockSite)
    {
      SyncFusionUtil.AddDocument(dockSite, typeof(TriggersTester), "triggerTestWindow", "Trigger Tester");
      SyncFusionUtil.AddDocument(dockSite, typeof(TriggersLogView), "triggerLogWindow", "Trigger Log");
      SyncFusionUtil.AddDocument(dockSite, typeof(HealingSummary), "healingSummaryWindow", "Healing Summary");
      SyncFusionUtil.AddDocument(dockSite, typeof(TankingSummary), "tankingSummaryWindow", "Tanking Summary");
      SyncFusionUtil.AddDocument(dockSite, typeof(DamageChart), "damageChartWindow", "DPS Trends");
      SyncFusionUtil.AddDocument(dockSite, typeof(DamageColumnChart), "damageBarChartWindow", "DPS Benchmark");
      SyncFusionUtil.AddDocument(dockSite, typeof(HealingChart), "healingChartWindow", "Healing Trends");
      SyncFusionUtil.AddDocument(dockSite, typeof(HealingColumnChart), "healingBarChartWindow", "HPS Benchmark");
      SyncFusionUtil.AddDocument(dockSite, typeof(TankingChart), "tankingChartWindow", "Tanking Trends");
      SyncFusionUtil.AddDocument(dockSite, typeof(ChatViewer), "chatWindow", "Chat Archive");
      SyncFusionUtil.AddDocument(dockSite, typeof(EventViewer), "specialEventsWindow", "Misc Events");
      SyncFusionUtil.AddDocument(dockSite, typeof(RandomViewer), "randomsWindow", "Random Rolls");
      SyncFusionUtil.AddDocument(dockSite, typeof(LootViewer), "lootWindow", "Looted Items");
      SyncFusionUtil.AddDocument(dockSite, typeof(TriggersView), "triggersWindow", "Trigger Manager");
      // The class is SpellResistStatsViewer; the dock name stays "spellResistsWindow" because that string is what a
      // saved dockSite.xml keys the operator's arrangement on. Renaming it would lose their layout, so only the type moved.
      SyncFusionUtil.AddDocument(dockSite, typeof(SpellResistStatsViewer), "spellResistsWindow", "Spell Resists");
      SyncFusionUtil.AddDocument(dockSite, typeof(SpellDamageStatsViewer), "spellDamageStatsWindow", "Spell Damage");
      SyncFusionUtil.AddDocument(dockSite, typeof(TauntStatsViewer), "tauntStatsWindow", "Taunt Usage");
      SyncFusionUtil.AddDocument(dockSite, typeof(NpcCombatStatsViewer), "npcCombatStatsWindow", "NPC Statistics");
      SyncFusionUtil.AddDocument(dockSite, typeof(DamageSummary), "damageSummaryWindow", "DPS Summary", true);
    }

    internal static async Task SendDiscordMessage(WebhookSource source, string content, string webhookUrl,
      int aggregate)
    {
      try
      {
        await DiscordWebhooks.EnqueueAsync(source, webhookUrl, content, WebhookAggregation.SecondsFor(aggregate))
          .ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        ThreadBoundary.Note("webhook enqueue", ex);
      }
    }

    internal static bool ToggleSetting(string setting, ImageAwesome icon)
    {
      var enabled = icon.Visibility == Visibility.Hidden;
      ConfigUtil.SetSetting(setting, enabled);
      icon.Visibility = enabled ? Visibility.Visible : Visibility.Hidden;
      return enabled;
    }

    internal static void CreateOpenLogMenuItems(MenuItem parent, RoutedEventHandler callback)
    {
      parent.Items.Add(CreateMenuItem("Now", "0", callback, EFontAwesomeIcon.Solid_CalendarDay));
      parent.Items.Add(CreateMenuItem("Last Hour", "1", callback, EFontAwesomeIcon.Solid_CalendarDay));
      parent.Items.Add(CreateMenuItem("Last  8 Hours", "8", callback, EFontAwesomeIcon.Solid_CalendarDay));
      parent.Items.Add(CreateMenuItem("Last 24 Hours", "24", callback, EFontAwesomeIcon.Solid_CalendarDay));
      parent.Items.Add(CreateMenuItem("Last 2 Days", "48", callback, EFontAwesomeIcon.Solid_CalendarAlt));
      parent.Items.Add(CreateMenuItem("Last  7 Days", "168", callback, EFontAwesomeIcon.Solid_CalendarAlt));
      parent.Items.Add(CreateMenuItem("Last 14 Days", "336", callback, EFontAwesomeIcon.Solid_CalendarAlt));
      parent.Items.Add(CreateMenuItem("Last 30 Days", "720", callback, EFontAwesomeIcon.Solid_CalendarAlt));
      parent.Items.Add(CreateMenuItem("Everything", null, callback, EFontAwesomeIcon.Solid_Infinity));

      static MenuItem CreateMenuItem(string name, string value, RoutedEventHandler handler, EFontAwesomeIcon awesome)
      {
        var imageAwesome = new ImageAwesome { Icon = awesome, Style = (Style)Application.Current.Resources["EQIconStyle"] };
        var menuItem = new MenuItem { Header = name, Tag = value };
        menuItem.Click += handler;
        menuItem.Icon = imageAwesome;
        return menuItem;
      }
    }

    /*
     * The Player/Pet UI helper region is gone (2026-10-09): it was six methods whose only job was keeping three window-side
     * COPIES of identity state in sorted order — Verified Players, Verified Pets and Pet Owners — one Dispatcher post per registry
     * sighting (`EventsNewVerifiedPlayer`/`EventsNewVerifiedPet`/`EventsNewPetMapping`, each inserting into a sorted
     * ObservableCollection and rewriting its dock header), plus two bulk fills at log open and a clear at close. The panes are
     * retired shells now, and the state they copied is answered in one place: the Identity Table's census (which the derive
     * rebuilds, so it cannot go stale) carries the verdict, the class AND the owner column.
     *
     * What survived, and why: `ClassList` below (game data, not identity state); `PlayerRegistry.EventsNewVerifiedPlayer`,
     * `EventsNewVerifiedPet` and the two removal events (the derivation subscribes — CombatCapture turns a sighting into an
     * IdentityEvent — so they are not UI plumbing); and `EventsNewPetMapping`'s declaration is DELETED with its only subscriber,
     * because nothing else listens for a learned pair.
     */
    internal static void InitClassList()
    {
      ClassList.Clear();
      ClassList.Add("");
      ClassList.AddRange(EQDataStore.Instance.GetClassList());
    }

    internal static void FireDamageSummaryOptionsChanged(string option) => EventsDamageSummaryOptionsChanged?.Invoke(option);

    internal static void FireHealingSummaryOptionsChanged(string option) => EventsHealingSummaryOptionsChanged?.Invoke(option);

    internal static void UpdateDeleteChatMenu(MenuItem deleteChat)
    {
      deleteChat.Items.Clear();
      ChatDB.GetArchivedPlayers().ForEach(player =>
      {
        var item = new MenuItem { IsEnabled = true, Header = player };
        deleteChat.Items.Add(item);

        item.Click += (_, _) =>
        {
          var msgDialog = new MessageWindow($"Clear Chat Archive for {player}?", Resource.CLEAR_CHAT,
            MessageWindow.IconType.Warn, "Yes");
          msgDialog.ShowDialog();

          if (msgDialog.IsYes1Clicked)
          {
            if (!ChatDB.Instance.DeleteArchivedPlayer(player))
            {
              deleteChat.Items.Remove(item);
              deleteChat.IsEnabled = deleteChat.Items.Count > 0;
            }
          }
        };
      });

      deleteChat.IsEnabled = deleteChat.Items.Count > 0;
    }

    internal static async Task CreateBackupAsync()
    {
      // get file name
      var filename = FileUtil.BuildBackupFilename();
      var pickedFile = FileDialogUtil.SaveFile(GetOwner(), null, "backup",
        "EQLogParser Backup Files (*.zip)|*.zip", string.Join("", filename.Split(Path.GetInvalidFileNameChars())));

      if (pickedFile != null)
      {
        var dialog = new MessageWindow($"Creating EQLogParser Backup", Resource.CREATE_BACKUP, MessageWindow.IconType.Save, null, null, false, true);
        dialog.Show();

        ChatDB.Instance.Stop();
        await Task.Delay(250);

        var accessError = false;
        var source = Environment.ExpandEnvironmentVariables(ConfigUtil.AppData);
        var backupFile = pickedFile;

        try
        {
          if (File.Exists(backupFile))
          {
            File.Delete(backupFile);
          }

          // create checkpoint before backup
          await TriggerStateDB.Instance.CreateCheckpoint();
          ZipFile.CreateFromDirectory(source, backupFile, CompressionLevel.Optimal, false);
        }
        catch (Exception ex)
        {
          accessError = true;
          Log.Error("Problem creating backup file.", ex);
        }
        finally
        {
          // init if enabled
          ChatDB.Instance.Init();
          await UiUtil.InvokeAsync(() =>
          {
            dialog.Close();

            if (accessError)
            {
              new MessageWindow("Error Creating Backup. See log file for details.", Resource.CREATE_BACKUP,
                MessageWindow.IconType.Save).ShowDialog();
            }
          });
        }
      }
    }

    internal static void Restore()
    {
      // No start folder: a restore can come from anywhere, so let Windows show what it likes. Null also covers
      // "cancelled" and "the chooser could not be shown", which are handled the same way — nothing happens.
      var pickedFile = FileDialogUtil.PickFile(GetOwner(), null, "backup restore", "EQLogParser_backup.zip|*.zip");
      if (pickedFile != null)
      {
        Task.Delay(150).ContinueWith(async _ =>
        {
          string temp = null;
          var worked = false;
          var source = Environment.ExpandEnvironmentVariables(ConfigUtil.AppData);

          try
          {
            using var archive = ZipFile.OpenRead(pickedFile);
            // Check for the presence of the folder at the top level
            var containsFolder = archive.Entries
              .Any(entry => entry.FullName.StartsWith("config/triggers.db", StringComparison.OrdinalIgnoreCase));

            if (containsFolder)
            {
              UiUtil.InvokeNow(() =>
              {
                new MessageWindow("Click OK to Restore and Restart.", Resource.RESTORE_FROM_BACKUP, MessageWindow.IconType.Info).ShowDialog();
              });

              if (Directory.Exists(source))
              {
                temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
                ZipFile.CreateFromDirectory(source, temp, CompressionLevel.Optimal, false);
                Directory.Delete(source, true);
              }

              Directory.CreateDirectory(source);
              ZipFile.ExtractToDirectory(pickedFile, source);
              worked = true;

              await Task.Delay(500);
              UiUtil.InvokeNow(() =>
              {
                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _mainWindow.Close();
              });

              // restart
              var processModule = Process.GetCurrentProcess().MainModule;
              if (processModule != null)
              {
                var exePath = processModule.FileName;
                Process.Start(exePath);
              }

              if (!string.IsNullOrEmpty(temp) && File.Exists(temp))
              {
                File.Delete(temp);
              }

              UiUtil.InvokeNow(() =>
              {
                Application.Current.Shutdown();
              });
            }
            else
            {
              await UiUtil.InvokeAsync(() =>
              {
                new MessageWindow("Invalid backup file. Cannot restore.", Resource.RESTORE_FROM_BACKUP).ShowDialog();
              });
            }
          }
          catch (Exception ex)
          {
            Log.Error("Problem restoring backup file.", ex);

            // restore
            if (!worked && !string.IsNullOrEmpty(temp))
            {
              try
              {
                await UiUtil.InvokeAsync(() =>
                {
                  new MessageWindow("Problem restoring backup. See Log for details.", Resource.RESTORE_FROM_BACKUP).ShowDialog();
                  Application.Current.ShutdownMode = ShutdownMode.OnLastWindowClose;
                });
                Directory.Delete(source, true);
                ZipFile.ExtractToDirectory(temp, source);
              }
              catch (Exception e)
              {
                Log.Error("Problem rolling back restore.", e);
              }
            }
          }
        });
      }
    }

    internal static void ExportFights(string currentFile, List<Fight> fights)
    {
      var fileName = $"eqlog_{ConfigUtil.PlayerName}_{ConfigUtil.ServerName}-selected.txt";
      var pickedFile = FileDialogUtil.SaveFile(GetOwner(), null, "selected fights export", "Text Files (*.txt)|*.txt",
        string.Join("", fileName.Split(Path.GetInvalidFileNameChars())));

      if (pickedFile != null)
      {
        var dialog = new MessageWindow($"Saving {fights.Count} Selected Fights.", Resource.FILEMENU_SAVE_FIGHTS,
          MessageWindow.IconType.Save);

        Task.Delay(150).ContinueWith(async _ =>
        {
          var accessError = false;

          try
          {
            using (var os = File.Open(pickedFile, FileMode.Create))
            {
              var range = new TimeRange();
              fights.ForEach(fight =>
              {
                range.Add(new TimeSegment(fight.BeginTime - 15, fight.LastTime));
              });

              if (range.TimeSegments.Count > 0)
              {
                using var f = File.OpenRead(currentFile);
                var s = FileUtil.GetStreamReader(f, range.TimeSegments[0].BeginTime);
                while (!s.EndOfStream)
                {
                  var line = s.ReadLine();
                  if (string.IsNullOrEmpty(line) || line.Length <= AppSettings.ActionIndex)
                  {
                    continue;
                  }

                  var action = line[AppSettings.ActionIndex..];
                  if (ChatLineParser.ParseChatType(action) != null)
                  {
                    continue;
                  }

                  if (TimeRange.TimeCheck(line, range.TimeSegments[0].BeginTime, range, out var exceeds))
                  {
                    os.Write(Encoding.UTF8.GetBytes(line));
                    os.Write(Encoding.UTF8.GetBytes(Environment.NewLine));
                  }

                  if (exceeds)
                  {
                    break;
                  }
                }
              }
            }

            UiUtil.InvokeNow(() => dialog.Close());
          }
          catch (IOException ex)
          {
            Log.Error(ex);
            accessError = true;
          }
          catch (UnauthorizedAccessException uax)
          {
            Log.Error(uax);
          }
          catch (SecurityException se)
          {
            Log.Error(se);
          }
          catch (ArgumentNullException ane)
          {
            Log.Error(ane);
          }
          finally
          {
            await UiUtil.InvokeAsync(() =>
            {
              dialog.Close();

              if (accessError)
              {
                new MessageWindow("Error Saving. Can not access save file.", Resource.FILEMENU_SAVE_FIGHTS, MessageWindow.IconType.Save).ShowDialog();
              }
            });
          }
        });

        dialog.ShowDialog();
      }
    }

    // Selected fact membership and frozen identity travel to the worker; no board records are materialized.
    internal static void ExportWorkbook(DerivedSnapshot snapshot, IReadOnlyList<DerivedFight> fights, string customTitle)
    {
      var engine = DeriveEngine.Active;
      if (engine is null || snapshot?.Facts is null)
      {
        new MessageWindow("No Parsed Log Opened. Nothing to Export.", Resource.FILEMENU_SAVE_FIGHTS).ShowDialog();
        return;
      }

      var fileName = $"eqlog_{ConfigUtil.PlayerName}_{ConfigUtil.ServerName}-detailed.xlsx";
      var pickedFile = FileDialogUtil.SaveFile(GetOwner(), null, "detailed fight export", "Excel Workbook (*.xlsx)|*.xlsx",
        string.Join("", fileName.Split(Path.GetInvalidFileNameChars())));
      if (pickedFile == null) return;

      var facts = snapshot.Facts;
      var heals = snapshot.Heals;
      var localPlayer = ConfigUtil.PlayerName ?? string.Empty;
      var eventNames = string.Join(", ", fights.Select(f => f.Name).Distinct().Take(4));
      if (fights.Select(f => f.Name).Distinct().Count() > 4) eventNames += " \u2026";

      var title = string.IsNullOrWhiteSpace(customTitle) ? eventNames : customTitle;
      var sourceFile = AppSettings.CurrentLogFile ?? string.Empty;

      var dialog = new MessageWindow($"Saving {fights.Count} Selected Fights to Excel.", Resource.FILEMENU_SAVE_FIGHTS,
        MessageWindow.IconType.Save);
      string resultMessage = null;

      // Written beside its target under a temporary name, then moved: the chosen path is replaced only by a COMPLETE
      // package, so a throw halfway through no longer leaves a half-written .xlsx sitting where the operator clicked.
      var tempFile = pickedFile + "." + Guid.NewGuid().ToString("N") + ".eqlogtmp";

      Task.Delay(150).ContinueWith(_ =>
      {
        try
        {
          // Selection copying can be large too; preparation and writing both stay off the dispatcher.
          var options = engine.PrepareExport(snapshot, fights, title, sourceFile, localPlayer);
          if (options is null)
          {
            resultMessage = "Export canceled because the active log changed. "
              + "Select fights in the current log and try again.";
            return;
          }
          var summary = CaptureExport.Write(tempFile, facts, heals, options);
          File.Move(tempFile, pickedFile, true);
          Log.Info($"detailed export: {summary} to {pickedFile}");
        }
        catch (Exception ex)
        {
          Log.Error(ex);
          resultMessage = "Problem saving workbook. Check Error Log for details.";
        }
        finally
        {
          try
          {
            if (File.Exists(tempFile)) File.Delete(tempFile);
          }
          catch (Exception ex)
          {
            Log.Debug($"detailed export: temp file left behind: {ex.Message}");
          }

          UiUtil.InvokeAsync(() =>
          {
            dialog.Close();
            if (resultMessage is not null)
            {
              new MessageWindow(resultMessage, Resource.FILEMENU_SAVE_FIGHTS,
                MessageWindow.IconType.Warn).ShowDialog();
            }
          });
        }
      }, TaskScheduler.Default);

      dialog.ShowDialog();
    }

    internal static async Task ExportRaidReportAsync(DerivedSnapshot snapshot, IReadOnlyList<DerivedFight> fights, string customTitle)
    {
      if (_raidReportExporting) return;
      var engine = DeriveEngine.Active;
      if (engine is null || snapshot?.Facts is null)
      {
        new MessageWindow("No parsed log opened. Nothing to export.", Resource.FILEMENU_SAVE_FIGHTS).ShowDialog();
        return;
      }

      const string stale = "The log or fight list changed before the report could be saved. Select fights and try again.";
      _raidReportExporting = true;
      string result = null;
      try
      {
        var dial = int.TryParse(ConfigUtil.GetSetting("TankingSummaryDamageType"), out var value) && value is >= 0 and <= 2 ? value : 0;
        var options = RaidReportOptions.Capture(dial);
        var selected = fights.ToArray();
        var fileName = $"eqlog_{ConfigUtil.PlayerName}_{ConfigUtil.ServerName}-raid-report.html";
        var path = FileDialogUtil.SaveFile(GetOwner(), null, "raid report export", "HTML File (*.html)|*.html",
          string.Join("", fileName.Split(Path.GetInvalidFileNameChars())));
        if (path is null) return;

        result = await BuildAndPublishReportAsync(engine, snapshot, selected, options, customTitle, path, stale);
      }
      catch (Exception ex)
      {
        Log.Error(ex);
        result = "Problem saving the raid report. Check Error Log for details.";
      }
      finally
      {
        _raidReportExporting = false;
      }

      if (result is not null) new MessageWindow(result, Resource.FILEMENU_SAVE_FIGHTS).ShowDialog();
    }

    private static async Task<string> BuildAndPublishReportAsync(DeriveEngine engine, DerivedSnapshot snapshot,
      IReadOnlyList<DerivedFight> selected, RaidReportOptions options, string customTitle, string path, string stale)
    {
      if (!ReferenceEquals(engine, DeriveEngine.Active)) return stale;
      using var cancel = new CancellationTokenSource();
      var stop = cancel.Token;
      var dialog = new MessageWindow($"Building a report for {selected.Count} selected fights.", Resource.FILEMENU_SAVE_FIGHTS,
        MessageWindow.IconType.Save, dismissText: "Cancel");
      var closed = false;
      var captureChanged = false;
      dialog.Closed += (_, _) =>
      {
        closed = true;
        cancel.Cancel();
      };

      void OnActiveChanged()
      {
        if (ReferenceEquals(engine, DeriveEngine.Active)) return;
        captureChanged = true;
        cancel.Cancel();
      }

      var staged = new RaidReportFile(path);
      DeriveEngine.ActiveChanged += OnActiveChanged;
      try
      {
        dialog.Show();
        var result = await Task.Run(() =>
        {
          var scope = engine.PrepareReport(snapshot, selected, options, stop);
          if (scope is null) return stale;

          var data = RaidReportBuilder.Build(new RaidReportRequest(scope, customTitle ?? string.Empty, engine.SessionId, stop));
          if (data is null) return "The selected fights produced no numbers, so there was nothing to report.";
          staged.Write(writer => RaidReportHtmlWriter.Write(writer, data, stop), stop);
          return null;
        }, stop);

        // The final rename and the UI's capture changes cannot interleave. All materialization and writing are off-dispatcher.
        if (!ReferenceEquals(engine, DeriveEngine.Active)) return stale;
        stop.ThrowIfCancellationRequested();
        if (result is not null) return result;
        staged.Publish(stop);
        return null;
      }
      catch (OperationCanceledException) when (stop.IsCancellationRequested)
      {
        return captureChanged ? stale : null;
      }
      finally
      {
        DeriveEngine.ActiveChanged -= OnActiveChanged;
        if (!closed) dialog.Close();
        try
        {
          await Task.Run(staged.Dispose);
        }
        catch (Exception ex)
        {
          Log.Error(ex);
        }
      }
    }

    internal static void ExportAsHtml(Dictionary<string, SummaryTable> tables)
    {
      try
      {
        var fileName = DateUtil.GetCurrentDate("MM-dd-yy") + " ";
        if (tables.Values.FirstOrDefault() is { } summary)
        {
          fileName += summary.GetTargetTitle();
        }
        else
        {
          fileName += "No Summaries Exported";
        }

        var pickedFile = FileDialogUtil.SaveFile(GetOwner(), null, "html report export", "HTML Files (*.html)|*.html",
          string.Join("", fileName.Split(Path.GetInvalidFileNameChars())));

        if (pickedFile != null)
        {
          HtmlExport.SaveHtml(pickedFile, tables);
        }
      }
      catch (IOException ex)
      {
        Log.Error(ex);
      }
      catch (UnauthorizedAccessException uax)
      {
        Log.Error(uax);
      }
      catch (SecurityException se)
      {
        Log.Error(se);
      }
      catch (ArgumentNullException ane)
      {
        Log.Error(ane);
      }
    }

    internal static void OpenFileWithDefault(string fileName)
    {
      try
      {
        Process.Start(new ProcessStartInfo { FileName = fileName, UseShellExecute = true });
      }
      catch (Exception ex)
      {
        Log.Error(ex);
      }
    }

    /// <summary>
    /// Opens the application's own log file in the shell's default viewer. Called from the Help menu and from
    /// the tray icon menu, the same way About is reached from both.
    /// </summary>
    internal static void ViewErrorLog()
    {
      var fileAppender = Log.Logger.Repository.GetAppenders().OfType<FileAppender>().FirstOrDefault(fa => !string.IsNullOrEmpty(fa.File));
      if (fileAppender is not null)
      {
        OpenFileWithDefault("\"" + fileAppender.File + "\"");
      }
    }
  }
}
