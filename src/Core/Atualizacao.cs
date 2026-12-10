using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pulso
{
    // A versão nova achada pela procura: o que o cartão ao lado da cápsula e a notificação do Windows mostram
    class Novidade
    {
        public string Versao;                              // "1.7.2"; nulo quando a main só tem commits sem versão nova
        public int Mudancas;                               // commits à frente desta compilação
        public List<string> Itens = new List<string>();    // até três mudanças, tiradas das notas da versão
        public bool Previa;                                // diagnóstico (--previa-atualizacao): o cartão finge instalar
    }

    // Quem mostra o andamento da atualização: a janela do assistente ou o cartão ao lado da cápsula
    interface IAndamento
    {
        void Etapa(int pct, string passo);                 // um passo, com uma pausa curta para dar para ler
        void Progresso(int pct, string passo);             // progresso contínuo (o download), sem pausa
        void Andando(int de, int ate, string passo);       // passo sem medida (git, compilação): anda sozinho até "ate"
    }

    // Atualização. Instalado pelo projeto: compara o commit desta compilação com a branch main do GitHub (git fetch);
    // atualizar = git pull + build.cmd escondidos e troca do exe, pelo assistente. Instalado pelo download: compara com a última Release
    // do repositório, que é público (sem login); atualizar = baixar o Pulso.exe dela, trocar pelo instalado e reabrir.
    // A procura automática (2 min depois de abrir e a cada 12 h) nunca abre janela de login; o botão pode abrir.
    static class Atualizacao
    {
        public enum Situacao { Desconhecida, Procurando, EmDia, Disponivel, Baixando, Erro }

        const string Repo = "LucasDias777/Pulso";

        public static Situacao Estado { get; private set; }
        // Montado a cada leitura, no idioma da vez
        public static string Detalhe { get { var d = detalhe; return d == null ? null : d(); } }
        public static event Action Mudou;
        public static event Action NovaVersao;   // achada pela procura automática, uma vez por versão: cartão ou notificação
        public static bool PeloDownload { get { return Instalacao.Origem == null; } }
        public static Novidade Novidade { get; private set; }   // a da última procura; nula quando está em dia

        static SynchronizationContext ui;
        static Action sair;
        static Timer relogio;
        static int ocupado;
        static Func<string> detalhe;
        static object exeNovo;                  // o Pulso.exe da última Release, quando ela é mais nova
        static string tagNova;                  // a tag dela ("1.4-c0ffee1"), para o assistente dizer a versão
        static string avisada;                  // a versão nova já anunciada (ou já vista pelo botão)
        static HttpClient http;

        public static string Commit { get { return Compilacao.Commit; } }

        public static void Iniciar(SynchronizationContext contexto, Action sairDoApp)
        {
            ui = contexto;
            sair = sairDoApp;
            relogio = new Timer(delegate { Procurar(false); }, null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(12));
        }

        public static void Procurar(bool interativo)
        {
            string origem = Instalacao.Origem;
            if (Interlocked.Exchange(ref ocupado, 1) == 1) return;
            Definir(Situacao.Procurando, null);
            Task.Factory.StartNew(delegate
            {
                try
                {
                    if (origem != null) PeloGit(origem, interativo);
                    else PelaRelease(interativo);
                }
                catch (Exception e) { Log.Erro("procurar atualização", e); Definir(Situacao.Erro, () => e.Message); }
                finally { ocupado = 0; }
            });
        }

        static void PeloGit(string origem, bool interativo)
        {
            string erro;
            if (Git(origem, "fetch --quiet origin main", interativo, out erro) == null) { Falhou(erro); return; }
            string base_ = string.IsNullOrEmpty(Commit) ? "HEAD" : Commit;
            string n = Git(origem, "rev-list --count " + base_ + "..origin/main", false, out erro);
            int novas;
            if (n == null || !int.TryParse(n.Trim(), out novas)) { Falhou(erro); return; }
            Novidade = novas > 0 ? DoGit(origem, base_, novas) : null;
            Encontrou(novas, "main+" + novas, interativo);
        }

        // Pelo projeto: a versão é a da Instalacao.cs da main (nula se não mudou) e as mudanças vêm das mensagens dos
        // commits novos, as linhas "- …" primeiro e, sem elas, o título de cada commit
        static Novidade DoGit(string origem, string base_, int novas)
        {
            var n = new Novidade { Mudancas = novas };
            string erro;
            string fonte = Git(origem, "show origin/main:src/Core/Instalacao.cs", false, out erro);
            var m = Regex.Match(fonte ?? "", "Versao\\s*=\\s*\"([^\"]+)\"");
            if (m.Success && m.Groups[1].Value != Instalacao.Versao) n.Versao = m.Groups[1].Value;
            n.Itens = Itens(Git(origem, "log --format=%B " + base_ + "..origin/main", false, out erro));
            if (n.Itens.Count == 0)
                foreach (var l in (Git(origem, "log -n 3 --format=%s " + base_ + "..origin/main", false, out erro) ?? "").Split('\n'))
                    if (l.Trim().Length > 0) n.Itens.Add(l.Trim());
            return n;
        }

        // As mudanças das notas da versão: as linhas "- …", só a primeira frase de cada, até três. A linha que só
        // troca o número da versão ("Instalacao e README: versão 1.7.1") não é novidade para quem usa
        public static List<string> Itens(string notas)
        {
            var l = new List<string>();
            foreach (var bruta in (notas ?? "").Split('\n'))
            {
                string s = bruta.Trim();
                if (!s.StartsWith("- ") && !s.StartsWith("* ")) continue;
                s = s.Substring(2).Trim();
                if (s.StartsWith("Instalacao", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Instalação e README", StringComparison.OrdinalIgnoreCase)) continue;
                int p = s.IndexOf(". ", StringComparison.Ordinal);
                if (p > 0) s = s.Substring(0, p);
                s = s.TrimEnd('.', ' ');
                if (s.Length == 0 || l.Contains(s)) continue;
                l.Add(s);
                if (l.Count == 3) break;
            }
            return l;
        }

        static void PelaRelease(bool interativo)
        {
            int status;
            var rel = Api("releases/latest", out status);
            string tag = Json.Str(rel, "tag_name");
            var exe = (Json.Arr(rel, "assets") ?? new object[0]).FirstOrDefault(a => Json.Str(a, "name") == "Pulso.exe");
            if (tag == null || exe == null) { FalhouApi(status); return; }
            int novas = 0;
            if (tag != Instalacao.Versao + "-" + Commit)
            {
                if (string.IsNullOrEmpty(Commit)) novas = 1;
                else
                {
                    // A Release à frente desta compilação ("ahead") é mais nova; "identical" ou "behind", em dia
                    var c = Api("compare/" + Commit + "..." + Uri.EscapeDataString(tag), out status);
                    string s = Json.Str(c, "status");
                    if (s == null) { FalhouApi(status); return; }
                    novas = s == "ahead" || s == "diverged" ? Math.Max(1, (int)(Json.Num(c, "ahead_by") ?? 1)) : 0;
                }
            }
            exeNovo = novas > 0 ? exe : null;
            tagNova = novas > 0 ? tag : null;
            Novidade = novas > 0 ? new Novidade { Versao = tag.Split('-')[0], Mudancas = novas, Itens = Itens(Json.Str(rel, "body")) } : null;
            Encontrou(novas, tag, interativo);
        }

        // versao: o que identifica a versão nova (a tag da Release, ou quantos commits a main está à frente)
        static void Encontrou(int novas, string versao, bool interativo)
        {
            if (novas == 0) Definir(Situacao.EmDia, null);
            else Definir(Situacao.Disponivel, () => novas == 1 ? "1 mudança nova".T() : "{0} mudanças novas".T(novas));
            Log.Info("atualização: " + (novas == 0 ? "em dia" : novas + " commit(s) novos"));
            // Notificação só na procura automática (quem clicou no botão já está vendo) e uma vez por versão
            if (novas == 0 || versao == avisada) return;
            avisada = versao;
            if (interativo) return;
            Log.Info("atualização: avisada");
            var c = ui;
            Action avisar = delegate { var h = NovaVersao; if (h != null) h(); };
            if (c != null) c.Post(delegate { avisar(); }, null); else avisar();
        }

        // Abre o assistente no Pulso aberto, sem console. Pelo download: baixa a Release mostrando a porcentagem. Pelo
        // projeto: git pull e compilação escondidos (o que o atualizar.cmd fazia na janela preta). Os dois trocam o exe e,
        // no OK do fim, reabrem a versão nova. Falhou: o exe antigo volta e o assistente diz por quê.
        // Falso = não há o que instalar (a versão nova sumiu da última procura): quem chamou abre as Configurações
        public static bool Aplicar()
        {
            string origem = Instalacao.Origem;
            var exe = exeNovo;
            if (origem == null && exe == null) return false;
            if (Interlocked.Exchange(ref ocupado, 1) == 1) return true;
            Definir(Situacao.Baixando, null);
            // A tag é "<versão>-<commit>": a tela mostra só a versão
            string versao = origem == null && tagNova != null ? tagNova.Split('-')[0] : null;
            var a = new Assistente(Assistente.Modo.Atualizar, null, versao);
            a.Fazer = j => Executar(j, origem, exe);
            a.AoConcluir = Concluir;
            a.Show();
            return true;
        }

        // O mesmo trabalho, com o andamento no cartão ao lado da cápsula. "fim" recebe o erro (nulo = deu certo) na
        // thread do trabalho. Falso = não começou (nada para instalar, ou outra procura ou instalação em curso)
        public static bool AplicarNo(IAndamento j, Action<string> fim)
        {
            string origem = Instalacao.Origem;
            var exe = exeNovo;
            if (origem == null && exe == null) return false;
            if (Interlocked.Exchange(ref ocupado, 1) == 1) return false;
            Definir(Situacao.Baixando, null);
            Task.Factory.StartNew(delegate { fim(Executar(j, origem, exe)); });
            return true;
        }

        static string Executar(IAndamento j, string origem, object exe)
        {
            try
            {
                string erro = origem == null ? PelaReleaseAgora(j, exe) : PeloProjetoAgora(j, origem);
                if (erro != null) { Log.Info("atualização: falhou (" + erro + ")"); Definir(Situacao.Erro, () => "Não foi possível instalar a atualização: {0}".T(erro)); }
                return erro;
            }
            catch (Exception e)
            {
                Log.Erro("instalar atualização", e);
                string motivo = e.GetBaseException().Message;
                Definir(Situacao.Erro, () => "Não foi possível instalar a atualização: {0}".T(motivo));
                return motivo;
            }
            finally { ocupado = 0; }
        }

        // A versão nova já está no lugar: abre ela e fecha esta
        public static void Concluir()
        {
            Log.Info("atualização: versão nova instalada, reabrindo");
            Instalacao.ReabrirNovo();
            sair();
        }

        static string PelaReleaseAgora(IAndamento j, object exe)
        {
            string arq = BaixarExe(exe,
                (lidos, total) => j.Progresso(total > 0 ? (int)(lidos * 80 / total) : 0, "Baixando a versão nova… {0} de {1}".T(Kb(lidos), Kb(total))),
                () => j.Etapa(85, "Conferindo o arquivo baixado…".T()));
            j.Etapa(92, "Instalando a versão nova…".T());
            Instalacao.Trocar(arq);
            j.Etapa(100, "Pronto.".T());
            return null;
        }

        static string PeloProjetoAgora(IAndamento j, string origem)
        {
            string erro;
            j.Andando(5, 30, "Baixando a versão nova do GitHub…".T());
            if (Git(origem, "pull --ff-only", true, out erro) == null) return Motivo(erro);
            j.Andando(30, 85, "Compilando…".T());
            if ((erro = Compilar(origem)) != null) return erro;
            j.Etapa(90, "Instalando a versão nova…".T());
            string novo = Path.Combine(Instalacao.Pasta, "Pulso.exe.novo");
            File.Copy(Path.Combine(origem, "bin", "Pulso.exe"), novo, true);
            Instalacao.Trocar(novo);
            j.Etapa(100, "Pronto.".T());
            return null;
        }

        // O build.cmd num cmd escondido (sem janela); a saída vai para o log se falhar
        static string Compilar(string origem)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \"\"" + Path.Combine(origem, "build.cmd") + "\"\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = origem,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                var saida = p.StandardOutput.ReadToEndAsync();
                var falha = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(300000)) { try { p.Kill(); } catch { } return "A compilação demorou demais.".T(); }
                if (p.ExitCode == 0) return null;
                Log.Info("atualização: compilação falhou: " + (saida.Result + falha.Result).Trim().Replace("\r\n", " | "));
                return "A compilação falhou. O motivo está no log do Pulso (Configurações › Geral › Pasta de dados).".T();
            }
        }

        static string Kb(long bytes) { return Math.Max(1, (long)Math.Round(bytes / 1024.0)).ToString("N0", Idioma.Cultura) + " KB"; }

        // Grava o Pulso.exe da Release ao lado do instalado, só se o tamanho e o SHA-256 publicados pelo GitHub conferirem
        // e se ele for mesmo o Pulso. Lê em pedaços para mostrar a porcentagem do download
        static string BaixarExe(object exe, Action<long, long> progresso, Action conferindo)
        {
            byte[] dados;
            long total = (long)(Json.Num(exe, "size") ?? 0);
            using (var r = Http.GetAsync(Json.Str(exe, "browser_download_url"), HttpCompletionOption.ResponseHeadersRead).Result)
            {
                r.EnsureSuccessStatusCode();
                if (r.Content.Headers.ContentLength.HasValue) total = r.Content.Headers.ContentLength.Value;
                using (var s = r.Content.ReadAsStreamAsync().Result)
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[32768];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); progresso(ms.Length, total); }
                    dados = ms.ToArray();
                }
            }
            conferindo();
            string digest = Json.Str(exe, "digest");
            bool confere = dados.LongLength == (long)(Json.Num(exe, "size") ?? -1);
            if (confere && digest != null && digest.StartsWith("sha256:"))
                using (var sha = SHA256.Create())
                    confere = BitConverter.ToString(sha.ComputeHash(dados)).Replace("-", "").Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase);
            string arq = Path.Combine(Instalacao.Pasta, "Pulso.exe.novo");
            if (confere)
            {
                File.WriteAllBytes(arq, dados);
                try { confere = AssemblyName.GetAssemblyName(arq).Name == "Pulso"; }
                catch (BadImageFormatException) { confere = false; }
                if (!confere) File.Delete(arq);
            }
            if (!confere) throw new InvalidDataException("O arquivo baixado não confere com a versão publicada.".T());
            return arq;
        }

        static HttpClient Http
        {
            get
            {
                if (http == null)
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // + TLS 1.3
                    var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                    h.DefaultRequestHeaders.UserAgent.ParseAdd("Pulso/" + Instalacao.Versao + " (Windows)");
                    http = h;
                }
                return http;
            }
        }

        // JSON da API pública do GitHub, ou nulo (status = código HTTP; 0 = sem resposta)
        static object Api(string caminho, out int status)
        {
            status = 0;
            var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + Repo + "/" + caminho);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            try
            {
                using (var r = Http.SendAsync(req).Result)
                {
                    status = (int)r.StatusCode;
                    return r.IsSuccessStatusCode ? Json.Parse(r.Content.ReadAsStringAsync().Result) : null;
                }
            }
            catch (AggregateException e)
            {
                status = e.InnerException is TaskCanceledException ? -1 : 0;
                return null;
            }
        }

        static void FalhouApi(int status)
        {
            Log.Info("atualização: não consultou as Releases (HTTP " + status + ")");
            Definir(Situacao.Erro, () =>
                status == 0 ? "Sem conexão com o GitHub.".T() :
                status == -1 ? "O GitHub demorou demais para responder. Tente novamente mais tarde.".T() :
                status == 403 || status == 429 ? "O GitHub limitou as consultas. Tente de novo mais tarde.".T() :
                status == 404 ? "Nenhuma versão publicada no GitHub.".T() :
                "Não foi possível consultar o GitHub.".T());
        }

        static void Falhou(string erro)
        {
            Log.Info("atualização: não consultou (" + (erro ?? "").Trim().Replace('\n', ' ') + ")");
            Definir(Situacao.Erro, () => Motivo(erro));
        }

        static string Motivo(string erro)
        {
            if (string.IsNullOrEmpty(erro)) return "Não foi possível consultar o GitHub.".T();
            if (erro.Contains("not found") || erro.Contains("Authentication") || erro.Contains("could not read Username") || erro.Contains("terminal prompts disabled"))
                return "O GitHub não liberou o acesso ao repositório. Clique em Procurar atualização para entrar com a sua conta.".T();
            if (erro.Contains("Could not resolve host") || erro.Contains("unable to access")) return "Sem conexão com o GitHub.".T();
            string l = erro.Trim().Split('\n')[0].Trim();
            // Os erros escritos pelo Git() abaixo estão na tabela; o texto do próprio git passa igual
            return (l.Length > 140 ? l.Substring(0, 140) + "…" : l).T();
        }

        // Saída do git, ou nulo se falhou (erro = o que ele escreveu)
        static string Git(string pasta, string args, bool interativo, out string erro)
        {
            erro = null;
            var psi = new ProcessStartInfo("git", "-C \"" + pasta + "\" " + args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            if (!interativo) psi.EnvironmentVariables["GCM_INTERACTIVE"] = "never";
            try
            {
                using (var p = Process.Start(psi))
                {
                    var saida = p.StandardOutput.ReadToEndAsync();
                    var falha = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(interativo ? 180000 : 60000)) { try { p.Kill(); } catch { } erro = "O GitHub demorou demais para responder. Tente novamente mais tarde."; return null; }
                    erro = falha.Result;
                    return p.ExitCode == 0 ? saida.Result : null;
                }
            }
            catch (System.ComponentModel.Win32Exception) { erro = "Git não encontrado neste computador."; return null; }
        }

        static void Definir(Situacao s, Func<string> d)
        {
            Estado = s;
            detalhe = d;
            var c = ui;
            Action avisar = delegate { var h = Mudou; if (h != null) h(); };
            if (c != null) c.Post(delegate { avisar(); }, null); else avisar();
        }
    }
}
