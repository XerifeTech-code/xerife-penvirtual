using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PenVirtual
{
    /// <summary>
    /// Anúncios discretos (Adsterra) num WebView2 isolado. Só abre página nova no navegador se a
    /// pessoa clicou no anúncio; nada de popunder. Cada quadro tem "✕ Fechar anúncio" → apoio.
    /// </summary>
    public static class Anuncios
    {
        public static readonly Dictionary<string, string> Chaves = new Dictionary<string, string>
        {
            { "728x90",  "b49762c04222fa5109e9c277a0524468" },
            { "468x60",  "f6338a90219643b710d72a2b7379518e" },
            { "320x50",  "34d238f25ea548637d6def7ba220d86d" },
            { "300x250", "243d8f21f0172bc4a01a154405f8991d" },
            { "160x600", "b2e893a6037b308bad217455bd8ca127" },
            { "160x300", "b94412343b4c3db6392592e3958c65cd" },
        };

        static CoreWebView2Environment env;
        static readonly List<KeyValuePair<Border, WebView2>> montados = new List<KeyValuePair<Border, WebView2>>();
        static DateTime ultimoClique = DateTime.MinValue;
        public static bool Disponivel = true;
        public static Action AoFechar;

        public static string PastaDados
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XerifePenVirtual"); }
        }

        static async Task<CoreWebView2Environment> Ambiente()
        {
            if (env != null) return env;
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch { Disponivel = false; return null; }
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(PastaDados, "WebView2"));
            return env;
        }

        static string Html(int w, int h, string chave)
        {
            return "<!DOCTYPE html><html><head><meta charset='utf-8'><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}body{width:" + w + "px;height:" + h + "px}</style></head><body>" +
                   "<script>atOptions = {'key' : '" + chave + "','format' : 'iframe','height' : " + h + ",'width' : " + w + ",'params' : {}};</script>" +
                   "<script data-cfasync='false' src='https://bauval.org/22/" + chave + "'></script></body></html>";
        }

        const string ScriptClique =
            "window.addEventListener('pointerdown',function(){try{chrome.webview.postMessage('clique')}catch(e){}},true);" +
            "window.addEventListener('blur',function(){setTimeout(function(){var a=document.activeElement;if(a&&a.tagName==='IFRAME'){try{chrome.webview.postMessage('clique')}catch(e){};a.blur();}},0)});";

        public static async Task Montar(Border alvo)
        {
            if (alvo == null || alvo.Child != null) return;
            string formato = alvo.Tag as string;
            string chave;
            if (formato == null || !Chaves.TryGetValue(formato, out chave)) return;
            var p = formato.Split('x');
            int w = int.Parse(p[0]), h = int.Parse(p[1]);
            CoreWebView2Environment e;
            try { e = await Ambiente(); } catch { Disponivel = false; return; }
            if (e == null) return;

            var caixa = new StackPanel();
            var topo = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var fechar = new Button
            {
                Content = "✕ Fechar anúncio",
                Cursor = System.Windows.Input.Cursors.Hand,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x97, 0xAD)),
                FontSize = 11,
                ToolTip = "Tirar os anúncios com uma chave de apoio",
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
                    "<Border x:Name='b' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Background='#141B29' BorderBrush='#22304A' BorderThickness='1' CornerRadius='6' Padding='8,2'><ContentPresenter/></Border>" +
                    "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#00E676'/></Trigger></ControlTemplate.Triggers></ControlTemplate>"),
            };
            fechar.Click += (s, a) => { var f = AoFechar; if (f != null) f(); };
            DockPanel.SetDock(fechar, Dock.Right);
            topo.Children.Add(fechar);
            topo.Children.Add(new TextBlock
            {
                Text = w < 300 ? "Patrocinado" : "Patrocinado · ajuda a manter a ferramenta grátis",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x80)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (w < 300) { topo.Children.Clear(); fechar.HorizontalAlignment = HorizontalAlignment.Right; caixa.Children.Add(new TextBlock { Text = "Patrocinado", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x80)), Margin = new Thickness(0, 0, 0, 3) }); caixa.Children.Add(fechar); fechar.Margin = new Thickness(0, 0, 0, 5); }
            else caixa.Children.Add(topo);

            var wv = new WebView2 { Width = w, Height = h, DefaultBackgroundColor = System.Drawing.Color.Transparent };
            var moldura = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x10, 0x16, 0x22)), Child = wv };
            caixa.Children.Add(moldura);
            alvo.Child = caixa;
            alvo.Visibility = Visibility.Visible;
            montados.Add(new KeyValuePair<Border, WebView2>(alvo, wv));

            try
            {
                await wv.EnsureCoreWebView2Async(e);
                var c = wv.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled = false;
                c.Settings.AreDevToolsEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.AreBrowserAcceleratorKeysEnabled = false;
                await c.AddScriptToExecuteOnDocumentCreatedAsync(ScriptClique);
                c.WebMessageReceived += (s, a) => ultimoClique = DateTime.UtcNow;
                c.NewWindowRequested += (s, a) =>
                {
                    a.Handled = true;
                    if (DateTime.UtcNow - ultimoClique < TimeSpan.FromSeconds(3)) { ultimoClique = DateTime.MinValue; Abrir(a.Uri); }
                };
                string pagina = Apoio.Site + "/anuncio-" + formato;
                bool reserva = false;
                c.NavigationStarting += (s, a) =>
                {
                    var u = a.Uri ?? "";
                    if (u.StartsWith("data:") || u.StartsWith("about:") || u.StartsWith(pagina)) return;
                    a.Cancel = true;   // o anúncio tentou trocar a página inteira
                    if (a.IsUserInitiated || DateTime.UtcNow - ultimoClique < TimeSpan.FromSeconds(3)) { ultimoClique = DateTime.MinValue; Abrir(u); }
                };
                c.NavigationCompleted += (s, a) =>
                {
                    // página do site fora do ar? usa o código direto
                    if (!reserva && (!a.IsSuccess || a.HttpStatusCode >= 400))
                    {
                        reserva = true;
                        c.NavigateToString(Html(w, h, chave));
                    }
                };
                c.Navigate(pagina);
            }
            catch
            {
                alvo.Child = null;
                alvo.Visibility = Visibility.Collapsed;
            }
        }

        static void Abrir(string url)
        {
            if (string.IsNullOrEmpty(url) || !(url.StartsWith("http://") || url.StartsWith("https://"))) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        /// <summary>WebView2 fica por cima de tudo (é uma janela nativa): esconde durante janelas modais.</summary>
        public static void Ocultar(bool ocultar)
        {
            foreach (var kv in montados)
                if (kv.Key.Child != null) kv.Value.Visibility = ocultar ? Visibility.Hidden : Visibility.Visible;
        }

        public static void RemoverTodos()
        {
            foreach (var kv in montados)
            {
                try { kv.Value.Dispose(); } catch { }
                kv.Key.Child = null;
                kv.Key.Visibility = Visibility.Collapsed;
            }
            montados.Clear();
        }
    }
}
