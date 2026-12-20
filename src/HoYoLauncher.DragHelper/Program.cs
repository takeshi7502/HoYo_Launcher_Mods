using System;
using System.IO;
using System.Windows.Forms;

namespace HoYoLauncherShareDrag
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string file = null;
            string hint = null;
            string closeText = null;
            int x = int.MinValue;
            int y = int.MinValue;

            for (var i = 0; i < args.Length; i++)
            {
                var next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "--file":
                        file = next;
                        i++;
                        break;
                    case "--hint":
                        hint = next;
                        i++;
                        break;
                    case "--close":
                        closeText = next;
                        i++;
                        break;
                    case "--x":
                        if (int.TryParse(next, out var px)) x = px;
                        i++;
                        break;
                    case "--y":
                        if (int.TryParse(next, out var py)) y = py;
                        i++;
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            {
                MessageBox.Show(
                    "Không tìm thấy file zip để chia sẻ.",
                    "Chia sẻ mod",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            Application.Run(new DragCardForm(file, hint, closeText, x, y));
        }
    }
}
