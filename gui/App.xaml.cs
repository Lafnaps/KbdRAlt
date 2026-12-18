// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Windows;

namespace KbdRAlt.Config;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length==0 || e.Args is ["--legacy" or "--editor-v2" or "--key-probe" or "--m4-release"])
        {
            Language.Initialize();
            Profiles.Appearance.Initialize();
        }
        if (e.Args is ["--legacy"]) {
            base.OnStartup(e); new MainWindow().Show(); return;
        }
        if (e.Args is ["--editor-v2"]) {
            base.OnStartup(e); new Profiles.ProfileWindow().Show(); return;
        }
        if (e.Args is ["--generation", var operation, var revision, var filename]) {
            try {
                Profiles.ProfileStore.Apply(operation, Guid.Parse(revision), operation == "rollback" ? null : Profiles.ProfileStore.ReadFile(filename));
                Shutdown(0);
            } catch (Exception ex) {
                Console.Error.WriteLine(ex.Message); Shutdown(1);
            }
            return;
        }
        if (e.Args is ["--m4-release"]) {
            base.OnStartup(e);
            new KeyProbe.M4ReleaseWindow().Show();
            return;
        }
        if (e.Args is ["--key-probe"]) {
            base.OnStartup(e);
            new KeyProbe.KeyProbeWindow().Show();
            return;
        }
        if (e.Args.Length > 0) {
            try {
                if (e.Args is ["--reset-rules"]) {
                    SystemState.Apply("reset", SystemState.Global, null);
                } else if (e.Args is ["--apply-rules", var path]) {
                    using var stream = File.OpenRead(path);
                    if (stream.Length > Limits.HeaderSize + Limits.MaxRules * Limits.RuleSize)
                        throw new ArgumentException("Rule table is too large.");
                    var bytes = new byte[checked((int)stream.Length)];
                    stream.ReadExactly(bytes);
                    SystemState.Apply("save", SystemState.Global, bytes);
                } else {
                    if (e.Args.Length != 4 || e.Args[0] != "--profile") throw new ArgumentException("Unknown arguments.");
                    var target = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(e.Args[2]));
                    var blob = e.Args[3] == "-" ? null : Convert.FromBase64String(e.Args[3]);
                    SystemState.Apply(e.Args[1], target, blob);
                }
                Environment.Exit(0);
            } catch (Exception ex) {
                MessageBox.Show(ex.Message, "KbdRAlt");
                Environment.Exit(1);
            }
            return;
        }
        base.OnStartup(e);
        if (Profiles.ProfileStore.Boot != null || ServiceQuery.StateOf("kbdralt")==null) new Profiles.ProfileWindow().Show();
        else new MainWindow().Show();
    }
}
