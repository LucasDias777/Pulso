using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Pulso
{
    // Onde mora o Claude Code deste computador. O do Windows (extensão do VS Code, terminal do Windows) fica em ~\.claude e
    // ~\.claude.json. Quem programa no WSL (o VS Code em "[WSL: Ubuntu]", o terminal do Ubuntu) tem um Claude Code à parte,
    // dentro da distro: /home/<usuário>/.claude e .claude.json, que o Windows enxerga em \\wsl$\<distro>\home\<usuário>.
    // O Pulso lê os dois ao mesmo tempo: sessões e custo vêm de ambos, e a leitura exata usa a credencial do que foi usado
    // por último (a conta costuma ser a mesma; o token de qualquer um serve).
    // Abrir o caminho de uma distro desligada a liga (sobe o Vmmem): nada aqui toca numa distro que não está ligada, e quem
    // lê de lá pergunta antes (WslLigado, Acessivel). A distro achada fica no config.json, para a próxima abertura saber
    // dela mesmo com o WSL ainda desligado.
    static class ClaudeLocal
    {
        public static string Distro { get; private set; }     // distro com Claude Code (nulo = nenhuma)
        public static string HomeWsl { get; private set; }    // \\wsl$\<distro>\home\<usuário>
        public static bool TemWsl { get { return Distro != null; } }
        public static bool WslLigado { get { return Distro != null && Ligada(Distro); } }

        // Pasta .claude de cada um
        public static string DirWindows
        {
            get
            {
                string v = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return string.IsNullOrEmpty(v) ? Path.Combine(Caminhos.Home, ".claude") : v;
            }
        }
        public static string DirWsl { get { return HomeWsl == null ? null : Path.Combine(HomeWsl, ".claude"); } }
        public static string ContaWindows
        {
            get
            {
                string v = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return Path.Combine(string.IsNullOrEmpty(v) ? Caminhos.Home : v, ".claude.json");
            }
        }

        // De qual dos dois sai a credencial e a conta (ver EscolherPrincipal). Caminhos.ClaudeHome segue este
        static volatile bool principalWsl;
        public static bool PrincipalNoWsl { get { return principalWsl; } }
        public static string HomePrincipal { get { return principalWsl ? HomeWsl : null; } }
        // Dá para ler a credencial e a conta agora (no WSL, só com a distro ligada)
        public static bool Acessivel { get { return !principalWsl || WslLigado; } }

        // Caminho de uma pasta do Linux visto do Windows (/proc/123 → \\wsl$\Ubuntu\proc\123)
        public static string NaDistro(string caminhoLinux)
        {
            if (HomeWsl == null) return null;
            var partes = HomeWsl.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries); // wsl$, Ubuntu, home, x
            if (partes.Length < 2) return null;
            return @"\\" + partes[0] + @"\" + partes[1] + caminhoLinux.Replace('/', '\\');
        }

        // O Claude Code do WSL foi achado com o Pulso aberto (a distro ligou depois dele)
        public static event Action Achou;

        const string Lxss = @"Software\Microsoft\Windows\CurrentVersion\Lxss";
        static Timer procurar;

        class Candidato
        {
            public string Distro, Home;
            public bool Credencial, Pasta;
            public DateTime Atividade;
        }

        // Na abertura: acha o Claude Code do WSL, se houver, e escolhe de onde sai a credencial
        public static void Resolver()
        {
            try { Achar(); }
            catch (Exception e) { Log.Erro("claude: procurar o Claude Code do WSL", e); Distro = null; HomeWsl = null; }
            if (TemWsl) Log.Info("claude: Claude Code também no WSL (" + Distro + "), em " + HomeWsl + (WslLigado ? "" : "; distro desligada, leitura quando ela ligar"));
            EscolherPrincipal();
            // Distro que ainda vai ligar (ou ganhar o Claude Code): confere de minuto em minuto, só enquanto nenhuma tem
            if (!TemWsl && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")) && DistrosRegistradas().Count > 0)
                procurar = new Timer(delegate { ProcurarDeNovo(); }, null, 60000, 60000);
        }

        static void Achar()
        {
            Distro = null; HomeWsl = null;
            // CLAUDE_CONFIG_DIR é escolha explícita de pasta, como no próprio Claude Code
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"))) return;
            var registradas = DistrosRegistradas();
            if (registradas.Count == 0) return;
            var ligadas = DistrosLigadas(true);
            var c = Config.Atual;
            bool lembrada = !string.IsNullOrEmpty(c.ClaudeWslDistro) && !string.IsNullOrEmpty(c.ClaudeWslHome) && registradas.Contains(c.ClaudeWslDistro);
            // A de antes, desligada: segue com ela sem abrir o caminho
            if (lembrada && !ligadas.Contains(c.ClaudeWslDistro)) { Distro = c.ClaudeWslDistro; HomeWsl = c.ClaudeWslHome; return; }
            var melhor = Melhor(registradas.Where(ligadas.Contains));
            if (melhor != null) { Usar(melhor); return; }
            // A anotada antes sumiu do WSL, ou está ligada e sem o Claude Code: esquece
            if (c.ClaudeWslDistro != null)
            {
                c.ClaudeWslDistro = null; c.ClaudeWslHome = null; c.ClaudeWslVisto = DateTime.MinValue;
                c.Salvar();
            }
        }

        // Entre as pastas de usuário das distros ligadas que têm .claude: a com credencial e uso mais recente
        static Candidato Melhor(IEnumerable<string> distros)
        {
            var cands = new List<Candidato>();
            foreach (var d in distros)
                foreach (var h in HomesDa(d)) cands.Add(Avaliar(d, h));
            return cands.OrderByDescending(x => x.Credencial).ThenByDescending(x => x.Atividade).FirstOrDefault();
        }

        static void Usar(Candidato x)
        {
            Distro = x.Distro; HomeWsl = x.Home;
            var c = Config.Atual;
            if (c.ClaudeWslDistro == x.Distro && c.ClaudeWslHome == x.Home) return;
            c.ClaudeWslDistro = x.Distro; c.ClaudeWslHome = x.Home; c.ClaudeWslVisto = x.Atividade;
            c.Salvar();
        }

        static void ProcurarDeNovo()
        {
            try
            {
                var ligadas = DistrosLigadas(false);
                if (ligadas.Count == 0) return;
                var melhor = Melhor(DistrosRegistradas().Where(ligadas.Contains));
                if (melhor == null) return;
                procurar.Dispose();
                Usar(melhor);
                Log.Info("claude: Claude Code achado no WSL (" + Distro + "), em " + HomeWsl);
                EscolherPrincipal();
                var h = Achou;
                if (h != null) h();
            }
            catch (Exception e) { Log.Erro("claude: procurar no WSL", e); }
        }

        // De onde sai a credencial: do que tem credencial e foi usado por último. Com a distro desligada, do Windows, se ele
        // tiver; senão continua o WSL e a leitura espera a distro ligar. Chamado antes de cada consulta ao servidor
        public static void EscolherPrincipal()
        {
            if (!TemWsl) { principalWsl = false; return; }
            var w = Avaliar(null, Caminhos.Home);
            if (!WslLigado) { principalWsl = !w.Credencial; return; }
            var l = Avaliar(Distro, HomeWsl);
            bool antes = principalWsl;
            if (l.Credencial != w.Credencial) principalWsl = l.Credencial;
            else if (l.Credencial) principalWsl = l.Atividade >= w.Atividade;
            else principalWsl = !w.Pasta;
            if (principalWsl != antes) Log.Info("claude: credencial do Claude Code do " + (principalWsl ? "WSL (" + Distro + ")" : "Windows"));
            // Visto em uso: na próxima abertura, com a distro desligada, é o que decide entre os dois (ver Achar)
            var c = Config.Atual;
            if (l.Atividade > c.ClaudeWslVisto.AddHours(1)) { c.ClaudeWslVisto = l.Atividade; c.Salvar(); }
        }

        static Candidato Avaliar(string distro, string home)
        {
            var c = new Candidato { Distro = distro, Home = home };
            string dir = distro == null ? DirWindows : Path.Combine(home, ".claude");
            string conta = Path.Combine(home, ".claude.json"); // com CLAUDE_CONFIG_DIR não há WSL (ver Achar)
            c.Pasta = Directory.Exists(dir);
            if (!c.Pasta) return c;
            c.Credencial = File.Exists(Path.Combine(dir, ".credentials.json")) || File.Exists(Path.Combine(dir, "credentials.json"));
            foreach (var p in new[] { Path.Combine(dir, ".credentials.json"), conta, Path.Combine(dir, "projects"), Path.Combine(dir, "sessions") })
            {
                try
                {
                    var t = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : Directory.Exists(p) ? Directory.GetLastWriteTimeUtc(p) : DateTime.MinValue;
                    if (t > c.Atividade) c.Atividade = t;
                }
                catch { }
            }
            return c;
        }

        // Pastas de usuário da distro que têm .claude (só com ela ligada)
        static List<string> HomesDa(string distro)
        {
            var r = new List<string>();
            string raiz = Raiz(distro);
            if (raiz == null) return r;
            try
            {
                string home = Path.Combine(raiz, "home");
                if (Directory.Exists(home))
                    foreach (var h in Directory.GetDirectories(home))
                        if (Directory.Exists(Path.Combine(h, ".claude"))) r.Add(h);
                string root = Path.Combine(raiz, "root");
                if (Directory.Exists(Path.Combine(root, ".claude"))) r.Add(root);
            }
            catch (Exception e) { Log.Erro("claude: listar usuários do WSL " + distro, e); }
            return r;
        }

        // \\wsl$ existe em todo Windows com WSL 2; \\wsl.localhost, só nos mais novos
        static string Raiz(string distro)
        {
            foreach (var p in new[] { @"\\wsl$\", @"\\wsl.localhost\" })
            {
                string r = p + distro;
                try { if (Directory.Exists(r)) return r; } catch { }
            }
            return null;
        }

        // Distros do usuário, pelo registro do WSL (sem abrir nenhuma). As do Docker Desktop não têm Claude Code
        public static List<string> DistrosRegistradas()
        {
            var r = new List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Lxss))
                {
                    if (k == null) return r;
                    foreach (var s in k.GetSubKeyNames())
                        using (var d = k.OpenSubKey(s))
                        {
                            string nome = d == null ? null : d.GetValue("DistributionName") as string;
                            if (string.IsNullOrEmpty(nome) || nome.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)) continue;
                            r.Add(nome);
                        }
                }
            }
            catch (Exception e) { Log.Erro("claude: ler distros do WSL", e); }
            return r;
        }

        // ---- Distros ligadas: "wsl -l --running -q" (uns 40 ms), guardado por 10 s ----
        static readonly object travaLigadas = new object();
        static HashSet<string> ligadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static DateTime ligadasEm = DateTime.MinValue;

        public static bool Ligada(string distro) { return DistrosLigadas(false).Contains(distro); }

        static HashSet<string> DistrosLigadas(bool agora)
        {
            lock (travaLigadas)
            {
                if (!agora && (DateTime.UtcNow - ligadasEm).TotalSeconds < 10) return ligadas;
                ligadas = PerguntarAoWsl();
                ligadasEm = DateTime.UtcNow;
                return ligadas;
            }
        }

        static HashSet<string> PerguntarAoWsl()
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
            if (!File.Exists(exe)) exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative", "wsl.exe");
            if (!File.Exists(exe)) return r;
            try
            {
                var psi = new ProcessStartInfo(exe, "-l --running -q") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var ms = new MemoryStream();
                    var copia = p.StandardOutput.BaseStream.CopyToAsync(ms);
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } return r; }
                    copia.Wait(1000);
                    var b = ms.ToArray();
                    // O wsl.exe escreve em UTF-16; com WSL_UTF8=1 no ambiente, em UTF-8
                    string texto = b.Length > 1 && b[1] == 0 ? Encoding.Unicode.GetString(b) : Encoding.UTF8.GetString(b);
                    var registradas = new HashSet<string>(DistrosRegistradas(), StringComparer.OrdinalIgnoreCase);
                    foreach (var l in texto.Replace("\0", "").Split('\n'))
                    {
                        string nome = l.Trim().TrimStart('\uFEFF');
                        if (registradas.Contains(nome)) r.Add(nome); // a frase de "nenhuma em execução" não é nome de distro
                    }
                }
            }
            catch (Exception e) { Log.Erro("claude: perguntar ao wsl.exe", e); }
            return r;
        }

        // ---- Caminho do Pulso.exe visto de dentro da distro (barra de status e limites do Claude Code de lá) ----
        // C:\Users\x\Pulso.exe → /mnt/c/Users/x/Pulso.exe, ou com a raiz que o /etc/wsl.conf der ([automount] root)
        public static string CaminhoNoLinux(string exeWindows)
        {
            if (exeWindows == null || exeWindows.Length < 3 || exeWindows[1] != ':') return exeWindows;
            string raiz = "/mnt/";
            try
            {
                string conf = WslLigado ? NaDistro("/etc/wsl.conf") : null;
                if (conf != null && File.Exists(conf))
                {
                    bool automount = false;
                    foreach (var linha in File.ReadAllLines(conf))
                    {
                        string l = linha.Trim();
                        if (l.StartsWith("[")) { automount = l.Equals("[automount]", StringComparison.OrdinalIgnoreCase); continue; }
                        if (!automount || !l.StartsWith("root", StringComparison.OrdinalIgnoreCase)) continue;
                        int i = l.IndexOf('=');
                        if (i < 0) continue;
                        string v = l.Substring(i + 1).Trim().Trim('"');
                        if (v.Length > 0) raiz = v.EndsWith("/") ? v : v + "/";
                    }
                }
            }
            catch { }
            return raiz + char.ToLowerInvariant(exeWindows[0]) + exeWindows.Substring(2).Replace('\\', '/');
        }
    }
}
