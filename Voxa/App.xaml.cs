using System;
using System.IO;
using System.Threading;
using System.Windows;
using Voxa.Audio;
using Voxa.Core;

namespace Voxa
{
    public partial class App : Application
    {
        static Mutex single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            single = new Mutex(true, "Voxa.Grabadora.UnaInstancia", out bool first);
            if (!first)
            {
                MessageBox.Show("Voxa ya está abierto. Búscalo en la barra de tareas o junto al reloj.", "Voxa", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
            DispatcherUnhandledException += (_, ex) =>
            {
                Log(ex.Exception);
                MessageBox.Show("Ocurrió un error inesperado:\n\n" + ex.Exception.Message + "\n\nVoxa sigue abierto. El detalle se guardó en .voxa\\errores.log.", "Voxa", MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log(ex.ExceptionObject as Exception);
            Mp3.Startup();
            try
            {
                var w = new MainWindow();
                MainWindow = w;
                w.Show();
            }
            catch (Exception ex)
            {
                Log(ex);
                MessageBox.Show("Voxa no pudo iniciar:\n\n" + ex.Message, "Voxa", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        static void Log(Exception ex)
        {
            if (ex == null) return;
            try { Directory.CreateDirectory(Config.Dir); File.AppendAllText(Path.Combine(Config.Dir, "errores.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n"); } catch { }
        }
    }
}
