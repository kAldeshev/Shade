using System;
using System.Threading;
using System.Windows.Forms;

namespace Shade
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            using (var mutex = new Mutex(true, Environment.GetEnvironmentVariable("SHADE_DIR") != null ? "Shade.SingleInstance.test" : "Shade.SingleInstance.v1", out bool created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new ShadeForm());
            }
        }
    }
}
