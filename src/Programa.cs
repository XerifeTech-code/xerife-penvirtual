using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace PenVirtual
{
    public static class Programa
    {
        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolver;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Registrar(e.ExceptionObject as Exception);

            // Rodando de dentro do pendrive virtual? Copia para fora antes, senão não dá para excluir a partição.
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                string raiz = Path.GetPathRoot(exe);
                bool noPendrive = File.Exists(Path.Combine(raiz, "PENVIRTUAL.TAG")) || File.Exists(Path.Combine(raiz, Motor.PastaFerramenta, Motor.ArquivoEstado));
                if (noPendrive && !args.Contains("--ja-copiado"))
                {
                    string dir = Path.Combine(Path.GetTempPath(), "XerifePenVirtual-" + DateTime.Now.ToString("HHmmss"));
                    Directory.CreateDirectory(dir);
                    string novo = Path.Combine(dir, "XerifePenVirtual.exe");
                    File.Copy(exe, novo, true);
                    Process.Start(new ProcessStartInfo(novo, "--ja-copiado --de-pendrive") { UseShellExecute = false, WorkingDirectory = dir });
                    return 0;
                }
            }
            catch { }

            PrepararWebView2();
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Registrar(e.Exception);
                MessageBox.Show("Algo deu errado: " + e.Exception.Message + "\n\nDetalhes em " + Path.Combine(Anuncios.PastaDados, "erro.log"), "Xerife PenVirtual", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Handled = true;
            };
            return app.Run(new MainWindow(args));
        }

        static void Registrar(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Anuncios.PastaDados);
                File.AppendAllText(Path.Combine(Anuncios.PastaDados, "erro.log"), DateTime.Now + "  " + ex + "\r\n\r\n");
            }
            catch { }
        }

        /// <summary>Os DLLs do WebView2 ficam dentro do exe (um arquivo só).</summary>
        static Assembly Resolver(object sender, ResolveEventArgs e)
        {
            string nome = new AssemblyName(e.Name).Name + ".dll";
            var asm = typeof(Programa).Assembly;
            string rec = asm.GetManifestResourceNames().FirstOrDefault(r => r.EndsWith("." + nome, StringComparison.OrdinalIgnoreCase) || r == nome);
            if (rec == null) return null;
            using (var s = asm.GetManifestResourceStream(rec))
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                return Assembly.Load(m.ToArray());
            }
        }

        static void PrepararWebView2()
        {
            try
            {
                string dir = Path.Combine(Anuncios.PastaDados, "bin");
                Directory.CreateDirectory(dir);
                string alvo = Path.Combine(dir, "WebView2Loader.dll");
                var asm = typeof(Programa).Assembly;
                string rec = asm.GetManifestResourceNames().FirstOrDefault(r => r.EndsWith("WebView2Loader.dll"));
                if (rec == null) return;
                using (var s = asm.GetManifestResourceStream(rec))
                {
                    if (!File.Exists(alvo) || new FileInfo(alvo).Length != s.Length)
                        using (var f = File.Create(alvo)) s.CopyTo(f);
                }
                CarregarLoader(dir);
            }
            catch { Anuncios.Disponivel = false; }
        }

        static void CarregarLoader(string dir)
        {
            Microsoft.Web.WebView2.Core.CoreWebView2Environment.SetLoaderDllFolderPath(dir);
        }
    }
}
