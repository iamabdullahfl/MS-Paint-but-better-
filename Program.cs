using System;
using System.Windows.Forms;

namespace Circles
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new CircleRectangular());
        }
    }
}
