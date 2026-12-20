using System;
using System.IO;
using System.Reflection;
using System.Windows;

namespace HoYoLauncherUpdate;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // The updater exe lives at the launcher root, but its .7z dependencies
        // stay in System\Update\bin so the root folder remains clean.
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            var name = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(name)) return null;
            string candidate = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "System", "Update", "bin", name + ".dll");
            return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        };
        base.OnStartup(e);
    }
}
