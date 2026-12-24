# 2.4.16 | 12/24/26
1. Updated proc list to include some older rogue poisons.
2. Performance improvements for identification system.
3. Fix for DPS Summary expanding forever.
4. Updated libraries.

# 2.4.15 | 12/19/26
1. Added new **HTML Raid Report** that replaces the summary table export.
2. Added **Spell Counts** to NPC right-click on the Fight List.
3. Updated **Best Sec** and **Busy** calculations for the Group View.
4. Fixed some pet damage attribution issues and added better discovery of warders.

# 2.4.14 | 12/08/26
1. Fix sorting of the Fight list.
2. Changed how received spells are found.
3. Updates to live spell DB.

# 2.4.13 | 11/20/26
1. Updated roster parsing to auto-load the latest seen in the log.
2. Fix for HP column in fight list showing too much damage.
3. Latest spells from beta. 

# 2.4.12 | 11/13/26
1. Added **NPC Statistics** window, starting with basic info.
2. Updated **Tanking** summary to group DD/DoT damage.
3. Parsing fixes for pet death messages and event zoning data.
4. Falling and simple env damage are being ignored again.
5. More fixes for counting absorbs and calculating Hit%.

# 2.4.11 | 11/10/26
1. Changed how the **Quick Share** dialogs are displayed so they should more reliably show up while playing.
2. Updated spell abbreviations to better handle names like **Fire VII Rk. II**
3. Filtering options added to the **Trigger Log** table.
4. Updated how Strikethrough and defensive Riposte message are counted.
5. Allow **EQLP:STOP** to work for tells to yourself.
6. Misc fixes and log file updates.

# 2.4.10 | 11/07/26
1. Updated **Hit Frequency** chart implementation to closer follow the benchmark charts. It should scale and perform a little better.
2. Added **Reset Text To Display** and **Reset Text to Speak/Sound to Play** properties to the Timer configuration.
3. Cleaned up the Timer **Categories** in the UI.
4. Latest spells from beta.

# 2.4.9 | 11/02/26
1. Updates to classification system.

# 2.4.8 | 11/01/26
1. Added option to aggregate **Webhook** messages into one call to Discord based on a selected time interval. Code provided by **ewiclip@github**
2. Added support for sending large messages (over 2000 characters) via **Webhook** by breaking the message up into multiple calls and including a footer to help put the messages back together. Code provided by **ewiclip@github**
3. Fixed **Log Search** losing very large result sets.
4. Latest spells from beta.

# 2.4.7 | 10/24/26
1. Added new **Damage Meter** settings. You can show or hide the DPS or Tanking tabs. Added SDPS and RDPS (rolling DPS) columns which can be shown/hidden.
2. Added **Busy** column to summary tables to represent active player time.
3. Fixes for the rolling DPS Line Chart.

# 2.4.6 | 10/18/26
1. Support parsing of very large numbers like Xanzerok hitting for 4.9 billion.
2. Renamed **Save** menu to **Export** and added an option for Excel.
3. Made more refinements to the new identification system.
4. Damage Meter UI cleanup.
5. Latest spells from beta.
6. Fixes to saving/updating config windows.

# 2.4.4 | 10/16/26
1. **Significantly** faster opening of large log files.
2. Added filtering and paging to **Identity** table.
3. Further refinements to the new identification system.
4. Better handling for charm pets.
5. Fix for Damage Meter not closing when in **Reset on Kill** mode.
6. Fix for **Chat Archive** not rolling over properly at midnight.
7. Possible fix for Overlays not opening on monitor to left of the main display.
8. Latest spells and library updates.

# 2.4.3 | 10/11/26
1. **Major Parsing Updates**
2. New identification system for determining players/npcs/pets.
3. Performance improvements to building the **Fight List**
4. Added checkbox to **Repeated Reset Time** that allows **{counter}** to reset similar to the GINA implementation.
5. Update spells from beta.
6. **Fight List** selection fixes.

# 2.4.1 | 09/25/26
1. Added dropdown to **Timelines** for customizing saved layouts.
2. **FCT Overlay** now has more **Arc** options in split mode.
3. Reduced memory usage during parsing and changing log files.
4. Fixed minor **Trigger** bugs and improved error handling.
5. Made file dialogs consistent and removed old DLLs.

# 2.4.0 | 09/18/26
1. **.NET 10 Now Required**
2. .NET 10 Performance improvements and fixes.
3. Added **Floating Combat Text** available under the **View** menu.
4. Added **View Error Log** to tray icon.
5. Updated the **Damage Meter** setup menus.
6. Upgraded to latest Syncfusion and other libraries.

# 2.3.63 | 09/03/26
1. Added **Dynamic Timer Name** option to Trigger Timers. This option decides whether **Trigger Variables** will be queried every time the timer updates or if those variables are only read and displayed once when the **Timer** is started.
2. EQLP now includes a **New Feature** for selecting an optional **TTS Engine**. Code provided by **willk@github**. Look under the **Tools** dropdown on **Trigger Manager** to try out/configure the **TTS Engine**. The additional choices are for **Kokoro** and **PiperTTS**. Brief descriptions are provided within the app.
3. **Linux Users** you will have to install a TTS Engine. See above. The old default will no longer work.
4. Updated installer to include libraries for older Windows installs.

# 2.3.61 | 08/31/26
1. Updated melee ADPS list to include SPA 467.
2. Fixed a number of NAG migration bugs.
3. Improved performance of importing triggers.
4. Misc library updates and bug fixes.

# 2.3.60 | 08/18/26
1. Updated Trigger Manager **Character List** to allow folders to be created for organization. Code provided by **Neclub**.
2. Some fixes to migrating NAG databases. You may want to re-run this.
3. Fix for Trigger tree allowing rename of root.

# 2.3.59 | 08/16/26
1. Added **Text Wrap** toggle to Text Overlays. 
2. Now allow browsing for custom **Sound Files** when configuring Triggers. 
3. **NAG Migration** as requested, if you want to attempt an import of your NAG database to EQLP there is a way to do this now under the **Tools** menu. It does not handle everything but it should cover a good amount. Note that it will generate a report to explain what worked and what didn't. To try it, click **Migrate NAG Database** and choose the NAG folder with all the json files.

# 2.3.58 | 07/25/26
1. Fix for alt timer name not seeing custom variables.
2. Updated match variable to better handle string vs number values.
3. Performance fixes.

# 2.3.57 | 07/23/26
1. **New Feature**. Added custom **Trigger Variables** to EQLP.
2. **Details**. There is a new tab on the **Trigger** properties window. It allows for custom variables to be set or cleared when the trigger is activated. In addition, there is now a **Match Variables** property that can be used to test those variables to determine if a trigger should activate as well as a **End Clear Variables** that can be used when timers expire. See the documentation for details.

# 2.3.56 | 07/12/26
1. Reworked the **Damage Meter** controls/menu to display properly on displays with varied DPI settings.
2. Fixed for DPS not being the default in **Damage Meter**.
3. Updated spell data.

# 2.3.55 | 06/13/26
1. Updated Trigger variable **{TS}** to support DZ time format: 3d:10h:00m:10s.
2. Updated **Trigger Search** to include comments, timer name, and all of the pattern fields.
3. Added Collapse All and Expand All on the right-click menu for Damage Summary, Breakdowns, Randoms, and Taunt Views.
4. Added EQL support for **cleave**, **reave**, and **smite**. Update was provided by **cord-b@github**
5. Fix for Timer/Text Overlay window dispaly bug on Linux. Update was provided by **stvsu@github**
6. More refactoring/cleanup so possible bugs expected.

# 2.3.54 | 05/23/26
1. Added right-click menu option to set a **Verified Player**.
2. More updates to how pet/player info is saved.
3. Fixed trigger log ordering when it hits the log limit.
4. Fixed error open large log file with **Quick Share** window open.
5. Updated Synfusion and some other libraries and code cleanup.
6. Updated with latest spell data.

# 2.3.53 | 05/09/26
1. Updated **Trends Charts** to display **Raid Group** data.
3. **Performance** improvements for opening large log files.
4. Changed verified pets to save state even when **Unassigned** in some cases.
5. Changed **Timeline** layout dropdown to work more like the roster dropdown.
6. Misc bug fixes and changes to reduce memory usage.

# 2.3.52 | 05/05/26
1. Added **padleft, padright, center** formatting options to text displayed by triggers. For example, if **Text to Display** contains **{s.padright:20}** then extra spaces will be added to the right of the text up till 20 characters have been accounted for. When used with **fixed width fonts** such as **Consolas** it allows for some cleaner text display.
2. Fixed bug where trigger cut/paste of a folder to itself could make your triggers disappear.
3. Fixed bug that would break pet assignment for mages and beastlords.
4. Cleanup/performance updates for building summary tables.

# 2.3.51 | 04/29/26
1. Added New Feature **Group View** to the **Damage Summary** to allow players to be grouped together and combine their damage statistics. In addition, the '/who all raid' information is parsed and available in a dropdown so that you can assign groups from it. Switch to **Group View** by using the existing dropdown that shows **Player +Pets** as an option.
2. Add a **Best Sec** column to the **Tank Summary**.
3. Made improvements to determining pets automatically.
4. Fixed some recent issues with parsing received spells.
5. Lots of re-org and code cleanup so expect some bugs.

# 2.3.50 | 04/11/26
1. There are **Major** UI changes in **Trigger Manager** when editing **Triggers** and **Overlays**. Some properties were moved to their own tab, categories were renamed, and some labels updated. All to make room for additional features in the future.
2. Added options for **Custom Idle Color** and **Custom Reset Color** to Trigger properties as well as the character settings when using Advanced mode. These work just like the previous option for **Custom Active Color**.
3. Added a **Match End Early Pattern #3** option to the **Timer End Early** section now that there is extra room to work with.
4. The **Timeline** charts like, **ADPS Timeline**, now support **saving** and **restoring layouts**. Make changes toe the chart, click **Manage Layouts** and create a layout. It will appear in the **Select a Layout** dropdown. The rest should be obvious.
5. Updated **Check for Updates** to query github.com APIs to be a little more reliable. Hopefully, auto update still works.
6. Fix for the classes dropdown on the **Damage Summary** table not showing child rows for pets when you choose a subset of classes to display.
7. Updated spells based on latest from Test server.
8. Updated Syncfusion as well as audio and caching libraries to the latest version. Should address some minor bugs.
9. Note that previous versios of EQLP will be more reliably available from the releases tab on github.
https://github.com/kauffman12/EQLogParser/releases

# 2.3.49 | 04/01/26
1. Bug fix for some missing Overlay options.

# 2.3.48 | 03/31/26
1. Added option to **Trends Chart** for viewing **Top 5** or **Top 10** when no players are selected.
2. Added **Import** and **Export** buttons to the **Dictionary** window in Trigger Manager. It uses a simple TSV file format.
3. Updated **Timer Overlays** sorting options to include **Timer Name (Natural)**. This will allow numbers in the **Timer Name** to be sorted numerically.
4. Added **Show Milliseconds** option to **Timer Overlays**.
5. Fixed order of **Timer Overlay** options.
6. Included latest Syncfusion and replaced some old libraries.

# 2.3.47 | 03/10/26
1. Added **Daily** option to **Log Management** scheduler.
2. Updated parsing to handle new **NPC death message** format.
3. Bug fixes for **Trigger Tester** displaying random errors in the log.
5. Updated to new minor **Syncfusion** version.
6. Digitally signed all DLLs/EXEs to work better with Win11 security updates.

# 2.3.46 | 02/08/26
1. Fixed missing data in the Healing Breakdown for the new spell info.
2. Updated Healing Breakdown to remember the top 3, 5, etc setting.

# 2.3.45 | 02/05/26
1. Updated Healing Breakdown to show additional spells info when viewing by the Healer/Healed option.
2. More updates to player class selection.
3. Updated spell data.

# 2.3.44 | 01/27/26
1. Limited some of the procs being counted to detect player class.
2. Note that the /who command can be used to help if class isn't shown.

# 2.3.43 | 01/24/26
1. Added Player Benchmark chart for healing.
2. Updated NPC list.
3. Fix for reflected spells causing npcs to be added as players.
4. Fix for initial bad window position causing a crash.

# 2.3.42 | 01/21/26
1. Implemented a more precise way to identify player class.
2. Manually setting player class is used as last resort/default.
3. Updated trigger variable to specify number range. New format: **{20<N<100}**
4. Updated how spells are determined from messages to be more accurate?
5. Upgraded to latest Synfusion library to fix some UI bugs.
6. Updates to try and lower memory usage.

# 2.3.41 | 12/14/25
1. Fixed abbreviated spell names for comparing spell counts.
2. Made check to fix off-screen window position more forgiving.

# 2.3.40 | 12/11/25
1. Performance improvements for **Trigger Log**.
2. Updated spells and procs from live.
3. Possible fix for loading currency in older EMU log files.

# 2.3.39 | 11/20/25
1. More spells from beta.
2. Small update to how player class is saved.

# 2.3.38 | 11/18/25
1. Added prompt before deleting from trigger folder tree.
2. Fix for wrong audio file being displayed in trigger settings.
3. Updated how damage meter crit rate values are checked.
4. More spells from beta.

# 2.3.37 | 11/16/25
1. Updated spells and proc from beta.

# 2.3.36 | 11/10/25
**!!NOTICE!!** Text Overlays were changed to use **Normal** Font Weight in v2.3.0. You may need to change yours back to **Bold** manually.

1. Update **Log Archive** basedon activity to check for login messages.
2. Fix for log archive also not running if you never changed settings after scheduling was implemented. It would think logging was turned off.
3. Added additional error logging.

# 2.3.35 | 11/08/25
1. Added option to disable **Text Drop Shadow** in Overlays.
2. Added **Close** menu to clear data and stop monitoring the open log file.
3. Fixed Text Overlays not using the full window after saving font changes.
4. Fixed Overlays capturing input before first display under Linux.
5. Changed minimize/maximize and damage meter button to support Linux.
6. Cleanup of damage meter UI.
7. Included spell and proc updates from beta.

# 2.3.34 | 11/06/25

1. Updated sharing of **Timer Bar Icons**. If the icon can not be found on the receiving system, it will allow you to edit the path manually in the **Trigger** settings. If the icon is a **EQ Icon** it will also attempt to find the file in one of the installed EQ folders and update the **Trigger** to use it automatically.
2. Added Trigger setting for **Voice Rate**.
3. Fix for damage meter not handling certain off-screen positions.
4. Fixed multiple issues involving the **Trigger Manager** folder tree.
5. Fix for character specific volume changes not always taking effect.
6. More audio updates.

# 2.3.32 | 11/02/25
1. Added **EQ Icon Picker**. This new feature was provided by **Herbivour** on Github. The **EQ Icon Picker** allows you to choose EQ Icons from your default or custom UI files and display them with **Timers**. Use `Click to Select Timer Bar Icon` and you'll be presented with an option for using the EQ Icon Picker.
2. Added app icon to all windows and cleaned up the Trigger Manager UI.
3. Update spells from beta.
4. Fix for hide text overlay not working.

# 2.3.30 | 10/29/25
1. Updated to better handle 'new' spell procs.
2. Another round of improving **Text Overlays**.
3. Cleanup/small performance updates for trigger processing.

# 2.3.29 | 10/26/25
1. Bug fixes from previous re-work.

# 2.3.28 | 10/25/25
1. Additional rework of **Timer Overlay** windows and processing improvements. May want to do some extra testing/check for bugs...
2. Updated **Trigger** properties to show invalid bar icons and audio.
3. Updated **Trigger Manager** to highlight invalid bar icons on import.
4. Removed borders from all trigger property controls for consistency.
5. Fix for not being able to edit an invalid timer bar icon.
6. Fix wav dropdown so it will update when files are renamed.
7. Fix for loot window dropdowns not resetting when data changes.
8. Misc bug fixes with quick share and dictionary windows.
9. Updated spells and proc lists from beta.

# 2.3.27 | 10/23/25
1. Added indicator in **Trigger Manager** to show triggers reload.
2. Fix for dictionary replacing parts of words not just whole words.
3. More cleanup in timer and text overlay windows.
4. Update NPC list from beta.

# 2.3.26 | 10/19/25
1. Fixes for recent **Trigger Processing** cleanup.
2. Fix for dynamic timer duration being inconsistent when timer repeated quickly.

# 2.3.25 | 10/18/25
1. Updated so audio will finish playing while you're changing trigger settings. Use the stop button or EQLP:STOP or uncheck your character if you need to stop audio.
2. Fix for **Quick Shares** not loading when opening a file for parse.
3. Fix crash when receiving Quick Share with the QS window open.
4. Many more **Trigger Processing** improvements.
5. Hopefully a fix for EMU crit parsing.

# 2.3.24 | 10/16/25
1. Added the following modifiers that can be used with **Trigger Variables**: number, upper, lower, and capitalize. Number is used to format a number based on the local region (adds commas in the U.S.) and the others should be obvious. **Example Usage: {n1.number} or {s.capitalize}**
2. Added **Streamer Mode** to Overlays so they show up in OBS. This requires using the Windows 10 Capture Mode setting.
3. Reworked **Trigger Processing** to improve performance.
4. Fixed log reader to better handle files being renamed.
5. Fixed problem where repeating timers could not be turned off.
6. Included some spell updates from beta.

# 2.3.23 | 10/13/25
1. Fix **Trigger Manager** tree sometimes disappearing after trigger import.
2. Fix for timers not stopping when turning off a single character.
3. Fixed error while changing default overlay while things are active.
4. Possible fix for triggers getting stuck/replayed.

# 2.3.22 | 10/09/25
1. Added options to **Log Search** for 6 months and 1 year back.
2. Updated **Log Management** to allow archiving on a specific day of the week.
3. Included updated spells from AAs and procs from beta.

# 2.3.21 | 09/28/25
1. Added **{timer-warn-time-value}** as a new Trigger variable. When specified it will be replaced with the configured timer **warning time** setting in any Display Text/Speak field where it is used.
2. Added **Private** setting to Triggers. Prevents accidental sharing via **Quick Share**.
3. Added multi-select **Classes** dropdown to **Player Benchmark**.
4. Added damage labels to **Player Benchmark**.
5. Performance improvements when using **End Early Timers**.
6. Updated to latest Syncfusion 31.1.17 libraries.

# 2.3.20 | 09/20/25
1. Updated **Classes** dropdowns on Summary Tables to allow multi-select.
2. Improved handling of audio devices being added/removed at runtime.
3. Fixed bug with TTS playback where audio could sometimes be corrupted.

# 2.3.19 | 09/14/25
1. Small update to loading voices during startup.

# 2.3.18 | 09/14/25
1. Added new option for **Timer Overlays** called **Hide Dupes**. This tries to hide duplicate timers when you have multiple characters configured to respond to the same exact thing. **Warning** This could potentially slow things down if used during a raid so use with caution. For any timer that has this problem have them go to a special overlay configured with this setting and try to limit the number of timers if possible.
2. Added a **Clear Logs** button to the Trigger Log.
3. EQLP now hides **Windows TTS Voices** that aren't working on your system.
4. Performance update to help when many characters are setup for **Triggers**.
5. Fixes for **Log Viewer** related to handling Regex.

# 2.3.17 | 09/02/25

1. More fixes for looted items view.

# 2.3.16 | 09/01/25

1. Added new **View Quick Share Stats** to the Quick Share window as well as the new Quick Share dialog. When clicked you'll be taken to a web page that displays the Quick Shares your parser currently knows about along with the number of times each key has been used or **Downloaded**. This may help during a raid to see if people have actually merged your new shares.
2. Changed **GINA** timer import to no longer select Fast Countdown.
3. Improvements to how looted items are recorded.
4. Fix for being unable to show a hidden windows task bar when maximized.
5. Fix for the top 3 and top 10 options in the **Healing Breakdown** not always showing the correct results.

# 2.3.15 | 08/07/25

1. Fixed some window sizing problems when maximized. The app should no longer go under the task bar and won't have weird padding around the window when maximized.
2. **Note** This may be the last update for a little while.

# 2.3.14 | 08/05/25

1. Added the ability to search the **Log Archive** from Log Search based on the selected player or current file and made some small UI improvements. Note that if you point the log archive configuration at a GINA archive folder it will search those existing files even if you don't use the EQLP archive feature.
2. Added better error handling for copying things to the clipboard. Hopefully, Quick shares should work now even if access is denied.
3. Added option to **Healing Breakdown** to limit players/spells shown.
4. Further reduced app start up time and improved splash screen updates.
5. Fixed bug where changing healing options didn't auto refresh the summary.
6. Fixed bug for **Not All Damage Opts Chosen** not showing for damage shields.
7. Updated the proc list with some missing spells.

# 2.3.13 | 08/01/25

1. **Renamed** windows under the **DPS/Healing/Tanking Menus** and added **Player Benchmark**. It is a new column chart for comparing players and is a work in-progress.
2. Updated layout serialization to try and avoid saving the layout if the app never leaves a minimized state. This should prevent the correct saved state from being lost.
3. Changed the default **Custom Active** and **Font** colors to white in the Trigger Manager character configuration. This is to help avoid accidentally hiding overlay text.
4. Implemented workaround to allow floating windows to be resized.
5. Updated option to disable the Damage Meter to also clear all data.
6. Fix for missing window border when starting maximized.
7. Fix for **Hit Frequency** chart range slider being partially hidden.
8. Moved software update check to its own thread to improve startup speed.
9. More code cleanup and small performance related improvements.

# 2.3.12 | 07/26/25

1. Improved caching of audio files when played by triggers.
2. **Performance** updates for log search.
3. Updated log search to allow searching of configured characters from Trigger Manager if advanced mode is enabled.
4. Log search will now use **Regex** automatically based on what is typed into the search box.
5. Updated the installer to cleanup unused/old files and to reference the most recent version of the .Net 8 Desktop run-time.

# 2.3.11 | 07/24/25

1. Additional **Performance** improvements to lower overall CPU usage when changing tabs and moving around the parser windows.
2. Added **Enable Chat Archive** to the Options menu. Uncheck this if you really don't want to use the archived chat feature.
3. Modernized the chat archive process with updated timers and async processing to avoid potential performance problems.
4. Updated Trigger and Overlay folder tree right-click menu to keep multiple items selected, closer to how it works in Windows, and prevented **Rename** from being enabled when mutliple items are selected.
5. Added **Import Warning** as orange highlighting on Triggers in the folder tree when they come from GINA with missing wav files.
6. Fix for Trigger Search failing in some cases.
7. Updated to latest Syncfusion library version 30.1.41.

# 2.3.10 | 07/22/25

1. **Performance** made improvements during app startup, most noticeble when auto monitoring log files and loading large verified player lists.
2. **Performance** updates to retune UI thread activity to try and lower CPU usage and replaced busy indicators on Trigger Manager with simple animated gifs as they used way more CPU than a busy indicator should.
2. Fix for **Spell Cast Order** not displaying seconds correctly.
3. More **UI updates** to windows that have Save/Close options for consistency and hopefully make things less confusing.

# 2.3.9 | 07/19/25

1. Added **Export CSV with Formatted Values** to the Options menu. It is on by default and causes CSV exports from the summary windows to display numbers using your local format. For example, 4,334,220.30. If this option is turned off it will export without formatting: 4334220.30
2. Fix for the **Create Backup** dialog not displaying properly.
3. Fix for **Clear Chat Archive** not displaying players/servers if the server name was too short. Should only have been impacting some EMU servers.
3. Made one last set of tweaks for restoring window position.

# 2.3.8 | 07/18/25

1. Added a **Repeated Threshold** to the trigger **Timer End Early Settings**. If you use `{repeated}` or `{counter}` to count the number of times a timer has been triggered, you can now end the timer early when the count reaches the specified value. When this happens, the count will also reset to zero even if the **Repeated Reset Time** hasn’t been reached.
2. Added **Remove All** option for overlays under the **Update Selected Triggers** menu.
3. Fixed a bug when using the **Update Selected Triggers** menu on a folder. It would often require two attempts to work and printed errors in the log file.
4. Fix that should help with saving EQLP in a maximized state on a second monitor.
5. Updated the description for each trigger property/field.

# 2.3.7 | 07/16/25

1. Added right-click menu to the **EQLogParser icon** in the system tray for Exit, Minimize/Restore, and About.
2. **Removed** the Trigger Variable section from the main Help menu and moved it to a button above where you define triggers so it's harder to miss.
3. Added some basic Regex info to the online docs.
4. Fixed bug where the parser would start very small instead of the last saved size.
5. Fixed some tooltips in Trigger Manager.

# 2.3.6 | 07/15/25

1. Updated to save active tab and try to switch to it at startup.
2. Updated to save window position when the window is moved and not just resized.
3. Added **Raid Time** to Parse Preview and cleaned up the options and labels.
4. Added a stop button to Trigger Manager that works the same as sending {EQLP:STOP}.
5. Fix for **{EQLP:STOP}** to fully remove active timers from all overlays.
6. Renamed **Close Overlays** to **Hide Overlays** as it's only intended to hide them until new data comes in. It does not remove text or timers from your Overlays.
7. Fix for the **Auto Enable** checkbox on the receive quick share dialog. If it is not checked then triggers will import as disabled.
8. Updated the search icon on the **Log Search** window to have pointer on hover to make it more obvious that it is clickable and to have color that's not usually used for a label or title.

# 2.3.5 | 07/13/25

1. Fix for **DPS Summary** loading incorrect times for some players on initial selection.
2. Updated List option formatting for sending parses to work better with Discord.

# 2.3.4 | 07/13/25

1. Added **Inline and List** options to Parse Preview. If you select **List** the selected parse will display with one player per line instead of one long string. This may be useful for pasting parses in Discord or other areas as it's easier to read. **Inline** is what it's always done.
2. Added **Time Interval** to Tanking Summary and Healing Summary similar to DPS Summary. Needed a good amount of re-work so **look out of any issues** when using this.
3. Included **Specials** with Healing and Tanking parses if enabled.
4. Updated **Non-Melee** Tanking Summary option to not count absorbed as non-melee hits.
5. Fix for shared triggers not updating.
6. Added note to character trigger config related to active and font color overrides.
7. Cleaned up some UI issues with the splash screen.

# 2.3.3 | 07/09/25

1. Enabled renaming of **Tabs** so you can organize multiple breakdowns easier. Restarting the app will reset the names. Double click on the tab to rename.
2. Fix for receiving **Quick Shares** not working in some cases.

# 2.3.2 | 07/06/25

1. Added **Custom Volume** to character configuration when using **Advanced Mode** in Trigger Manager. This value will override the global setting so each character can have their own volume. If triggers are modifying the volume as well the adjustment will be applied to the character volume.
2. Fixed bug when turning on/off triggers while they're still being processed could give errors. (may still happen in rare cases)

# 2.3.1 | 07/06/25

1. Perfomance improvements that should help with high usage of TTS.
2. Added **% Acc** and **% Hit** to the Damage Summary.
3. Added **Show Damage Percent** to the Damage Meter. It's just the percent of damage the player has done compared to the total. Where it displays may change.
4. Testing new build/release process.

# 2.3.0 | 07/06/25

1. Started 2.3.x and updated branding. New official site: **http://eqlogparser.kizant.net**
2. Releaste Notes and Trigger Variable docs are now hosted on the new site.
3. Hardware Acceleration is disabled under **Linux** as it unstable with WPF apps. Note that the WINELOADER environment variable is used to detect WINE.
4. Changed **{counter}** to work like GINA version. **{repeated}** remains unchanged. 
5. Fixed **{repeated}** when used with Alternate Timer Name. It was incorrectly counting when variables were used.
6. Added **{logtime}** that can be specified in Text to Display, Text to Speak, Text to Send, and Alt Timer Name fields. It will display the time from the log that caused the trigger to fire in the hh:mm:ss format.
7. Added **Font Weight** for Overlays to specify bold, thin, etc.
8. Added **Horizontal Alignment** to Text Overlays. Display text on the Left, Center, or Right.
9. Added **Close Pattern** to Text Overlays to allow a pattern from the log to close and clear the window. It is very simple and does not support any special variables like trigger patterns.
10. Changed **Fade Delay** to Text Overlays to allow values up to 99999 seconds.
11. Updated **Close Overlays** button to also clear Text Overlays.
12. {EQLP:STOP} is no longer case sensitive.
13. Added **Start with Window Minimized** to the Options menu.
14. Fixed parsing bug related to npcs names that contain the word hit. (again)

# 2.2.x

* **Summary and Timelines.** Added a way to manually assign classes. In addition, if a persona change is seen in the log it will attempt to assign the class to the new persona. Timelines now support drag and drop, zooming with Control+ and mouse wheel. Export formats are also now consistent pretty much everywhere.

* **Trigger Manager.** Overlays were re-worked to improve rendering performance and fix some bugs related to timers getting stuck. Many new trigger settings were added including timer icons, font color and active color overrides per trigger or per character, custom volume, matching against previous lines, and discord web hooks are now supported. Continued to improve support for importing from GINA. Implemented **Quick Share** for Overlays and **Trusted Player** list so that things can be auto-merged. Advanced mode now has a status to show if a log is active or missing. Implemented a search function so that you can find triggers based on the trigger name or pattern. Included support for mp3 files and older voices using the windows SAPI implementation may now be used.

* **New Features.** Added Create/Restore Backup so that settings may be saved and restored at a later time. This also includes a **BackupUtil.exe** in the EQLogParser directory so that a backup can be created from the command line. Impemented a **Wav Creator** so that you can generate text to speech using any of the configured voices and save the results to a file. Added a **Splash Screen** to show loading status as well as errors if they happen and a link to open the error log. Implemented better parsing support for **EMU** servers.

* **Linux Support.** EQLogParser now works completely with linux using WINE and I've included an optional text to speech engine that can be used as WINE 64bit does not support windows TTS.

* **.NET 8.0 Desktop Runtime.** Version 8.0.11+ of .NET is now required to run EQLogParser. This includes performance improvements and many features to help with development. It is supported until 2026 but expect a move to .NET 10 toward the end of 2025.

* **Improved Install Process.** Switched to using Inno Setup and an .exe based installer. Desktop icons no longer get moved/replaced and there are no longer problems with some install files not being updated. No longer need to 'repair' the install every so often when it stops working.

# 2.1.x

* **Log Management features.** It is available under Tools -> Log Management. Check the box to enable archiving, choose a folder for the archived files, select options from the two dropdowns. It will attempt to archive files that meet those criteria whenever the parser is started, whenever you add/enable a character's triggers or when you open a file to display a parse. Note that it will not archive randomly during a raid and it will wait for the parse to finish loading before attempting to archive.

* **Restore Open Views.** The parser will remember and re-open many of the application's windows/tabs upon restart. This appliies to everything under the View menu except for log search.

* **Look and Feel Menu Item under Options.** It has settings for Font Size, Font Family, and the previous Themes. Only a limited number of options are available at this time and a number of changes were made throughou the UI for things to adjust sizes better. Hopefully all the current combinations of Font Size/Family work well.

* **Audio Triggers and Text/Timer Overlays are fully supported.**
    * Look under View -> Triggers. 
    * Trigger Manager is for creating triggers and overlays. You can also import from GINA trigger files. See the triggerVariables document for differences.
    * Triggers can be shared with others via Quick Share where a key can be sent to someone else in game and it will download and install the triggers.
    * Added Phonetic Dictionary option to Trigger Manager. It's very simple as the TTS engine doesn't support anything too useful. However, you can specify a word to replace with another word or phrase by adding rows to the dictionary table. Adding too many entries could potentially slow processing so look out for that.
    * Quick Share Log is a table of all received quick shares as well as any that it sees in the log file that you load.
    * Trigger Log is a table that gets updated when triggers are fired. 
    * Trigger Tester allows you to paste log lines into a list and Run them as if you were playing. Then your triggers and overlays should fire and display. The real-time option takes timestamps into account and attempts to delay each line by the appropriate amount.
    * The Tools menu has an option for Opening the Trigger Sounds folder. You can add new .wav files there and they should show up as options in Trigger Manager.
    * If you created triggers in previos versions it's probably best to start over.

* **New Damage Meter.**
    * It has it's only menu under View -> Damage Meter.
    * The UI has been updated with a modern look and feel.
    * A Tank tab is available to view similar damage information for Tanks. It does not need to be configured. You can click back and forther between DPS and Tank while it's running.
    * There's a new optoin for smaller damage percent bars to allow the Overlay to use a little less space.
    * Added a Streamer Mode checkbox to the Damage Meter. If this is checked the meter will show up as a window when you alt-tab and it should also be visible/selectable in OBS

* **Added Help Menu.**
    * One option allows you to view these release notes.
    * Reporting an Issue takes you to the Github page for reporting bugs.
    * The About option takes you to the README on Github.
