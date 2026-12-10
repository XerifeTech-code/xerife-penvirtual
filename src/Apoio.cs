using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PenVirtual
{
    /// <summary>
    /// Chave de apoio da Xerife Tech: Pix de R$ 10 gera uma chave fixa (XRF-XXXX-XXXX-XXXX-XXXX)
    /// que tira os anúncios em qualquer computador. A ferramenta é grátis; o Pix é só apoio.
    /// A chave ativada fica em C:\ProgramData\XerifeTech\apoio-chave.ini e vale para todas as
    /// ferramentas da Xerife Tech naquele PC.
    /// </summary>
    public static class Apoio
    {
        public static string Site = Environment.GetEnvironmentVariable("XERIFE_APOIO_SITE") ?? "https://xerifetech.com";
        public static bool Simular = Environment.GetEnvironmentVariable("XERIFE_APOIO_SIMULAR") == "1";
        public const string Programa = "Xerife PenVirtual";
        static readonly TimeSpan Rever = TimeSpan.FromDays(7);

        public static string Pasta
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "XerifeTech"); }
        }
        public static string Arquivo { get { return Path.Combine(Pasta, "apoio-chave.ini"); } }

        static string idCache;
        public static string IdAparelho()
        {
            if (idCache != null) return idCache;
            string b = "";
            try
            {
                using (var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                                                          .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    b = (k == null ? "" : (k.GetValue("MachineGuid") as string ?? "")).ToLowerInvariant();
            }
            catch { }
            if (b == "") b = Environment.MachineName;
            using (var s = SHA256.Create())
            {
                var h = s.ComputeHash(Encoding.UTF8.GetBytes("xerife-apoio|" + b));
                idCache = BitConverter.ToString(h).Replace("-", "").ToLowerInvariant().Substring(0, 48);
            }
            return idCache;
        }

        public static string Normalizar(string chave)
        {
            var c = Regex.Replace((chave ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");
            if (c.StartsWith("XRF")) c = c.Substring(3);
            if (c.Length != 16) return null;
            return "XRF-" + c.Substring(0, 4) + "-" + c.Substring(4, 4) + "-" + c.Substring(8, 4) + "-" + c.Substring(12, 4);
        }

        public static Dictionary<string, string> Ler()
        {
            var d = Util.LerIni(Arquivo);
            string c;
            return d.TryGetValue("chave", out c) && Normalizar(c) != null ? d : null;
        }

        public static string ChaveAtiva()
        {
            var d = Ler();
            return d == null ? null : d["chave"];
        }

        static void Gravar(string chave, string token, bool teste)
        {
            try
            {
                Util.GravarIni(Arquivo, new Dictionary<string, string>
                {
                    { "chave", chave }, { "token", token ?? "" }, { "conferido", DateTime.UtcNow.ToString("o") },
                    { "teste", teste ? "1" : "0" }, { "programa", Programa },
                });
            }
            catch { }
        }

        public static void Apagar() { try { File.Delete(Arquivo); } catch { } }

        static async Task<Dictionary<string, object>> Post(string rota, Dictionary<string, object> corpo)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var h = new HttpClient { Timeout = TimeSpan.FromSeconds(25) })
            {
                h.DefaultRequestHeaders.UserAgent.ParseAdd("XerifePenVirtual/1.0");
                var conteudo = new StringContent(JsonMini.Serializar(corpo), Encoding.UTF8, "application/json");
                var r = await h.PostAsync(Site + "/?rest_route=/xerife-vendas/v1/apoio/" + rota, conteudo).ConfigureAwait(false);
                string t = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                Dictionary<string, object> j = null;
                try { j = JsonMini.Ler(t) as Dictionary<string, object>; } catch { }
                if (j == null) throw new Exception("O site respondeu " + (int)r.StatusCode + ".");
                j["http"] = (int)r.StatusCode;
                return j;
            }
        }

        public static string S(Dictionary<string, object> j, string k) { object v; return j != null && j.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static bool B(Dictionary<string, object> j, string k) { object v; return j != null && j.TryGetValue(k, out v) && v is bool && (bool)v; }

        /// <summary>Sem anúncios neste PC? Confere a chave no site 1x por semana; sem internet continua valendo.</summary>
        public static async Task<bool> SemAnuncios()
        {
            var d = Ler();
            if (d == null) return false;
            string t, c;
            if (Simular || (d.TryGetValue("teste", out t) && t == "1")) return true;
            DateTime ult;
            if (d.TryGetValue("conferido", out c) && DateTime.TryParse(c, null, System.Globalization.DateTimeStyles.RoundtripKind, out ult) && DateTime.UtcNow - ult < Rever) return true;
            try
            {
                var j = await Ativar(d["chave"]).ConfigureAwait(false);
                if (B(j, "ok")) return true;
                int http = Convert.ToInt32(j["http"]);
                if (http == 403) { Apagar(); return false; }   // chave desativada no painel
            }
            catch { }
            return true;
        }

        /// <summary>Ativa (ou confere) uma chave neste PC.</summary>
        public static async Task<Dictionary<string, object>> Ativar(string chave)
        {
            string c = Normalizar(chave);
            if (c == null) return new Dictionary<string, object> { { "ok", false }, { "mensagem", "A chave tem o formato XRF-XXXX-XXXX-XXXX-XXXX." }, { "http", 400 } };
            if (Simular)
            {
                bool ok = c.StartsWith("XRF-TEST");
                if (ok) Gravar(c, "simulado", true);
                return new Dictionary<string, object> { { "ok", ok }, { "mensagem", ok ? "" : "Chave não encontrada ou desativada." }, { "http", ok ? 200 : 403 } };
            }
            var j = await Post("chave", new Dictionary<string, object> { { "chave", c }, { "aparelho", IdAparelho() }, { "nome", Environment.MachineName }, { "programa", Programa } }).ConfigureAwait(false);
            if (B(j, "ok")) Gravar(c, S(j, "token"), false);
            return j;
        }

        static DateTime simuladoDesde;
        public static async Task<Dictionary<string, object>> CriarPix()
        {
            if (Simular)
            {
                simuladoDesde = DateTime.UtcNow;
                return new Dictionary<string, object> { { "ok", true }, { "id", "SIMULADO" }, { "valor", 10 }, { "teste", true }, { "copia_cola", "00020126PIX-DE-TESTE-XERIFE-PENVIRTUAL" }, { "qr", "" } };
            }
            return await Post("pix", new Dictionary<string, object> { { "aparelho", IdAparelho() }, { "nome", Environment.MachineName }, { "tipo", "chave" }, { "programa", Programa } }).ConfigureAwait(false);
        }

        public static async Task<Dictionary<string, object>> Status(string id)
        {
            if (Simular)
            {
                bool pago = id == "SIMULADO" && DateTime.UtcNow - simuladoDesde > TimeSpan.FromSeconds(8);
                var r = new Dictionary<string, object> { { "ok", true }, { "pago", pago } };
                if (pago) { r["chave"] = "XRF-TEST-7K4P-9QWE-2MZD"; Gravar("XRF-TEST-7K4P-9QWE-2MZD", "simulado", true); }
                return r;
            }
            var j = await Post("status", new Dictionary<string, object> { { "aparelho", IdAparelho() }, { "id", id } }).ConfigureAwait(false);
            if (B(j, "pago") && Normalizar(S(j, "chave")) != null) Gravar(Normalizar(S(j, "chave")), S(j, "token"), B(j, "teste"));
            return j;
        }
    }
}
