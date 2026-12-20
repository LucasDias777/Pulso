using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Pulso
{
    // Atividade das sessões do Claude Code pelo registro que ele mesmo mantém em ~/.claude/sessions/<pid>.json
    // ("status": busy | waiting | idle). Dispensa hooks: nada é instalado no settings.json.
    // Lê o do Windows e, com a distro ligada, o do Claude Code do WSL (ver ClaudeLocal), que o vigia do Windows não
    // enxerga: lá vale só a leitura de cada segundo.
    class ClaudeRegistro : IDisposable
    {
        FileSystemWatcher fsw;
        Timer relogio;
        int lendo;
        readonly Dictionary<string, string> statusAnterior = new Dictionary<string, string>();
        readonly Dictionary<string, DateTime> vivoConferido = new Dictionary<string, DateTime>(); // "w123" (Windows), "l123" (Linux)

        public event Action FimDeTurno;
        // O Claude Code do WSL é de versão nova (tem o registro); com a distro desligada não dá para conferir sem ligá-la
        public bool Disponivel { get { return Directory.Exists(Pasta) || ClaudeLocal.TemWsl; } }

        static string Pasta { get { return Path.Combine(ClaudeLocal.DirWindows, "sessions"); } }
        static string PastaWsl { get { return ClaudeLocal.TemWsl ? Path.Combine(ClaudeLocal.DirWsl, "sessions") : null; } }

        static IEnumerable<KeyValuePair<string, bool>> Arquivos()
        {
            if (Directory.Exists(Pasta))
                foreach (var a in Directory.GetFiles(Pasta, "*.json")) yield return new KeyValuePair<string, bool>(a, false);
            string[] doWsl = null;
            if (PastaWsl != null && ClaudeLocal.WslLigado)
                try { if (Directory.Exists(PastaWsl)) doWsl = Directory.GetFiles(PastaWsl, "*.json"); }
                catch (IOException) { } // a distro pode estar desligando
            if (doWsl != null)
                foreach (var a in doWsl) yield return new KeyValuePair<string, bool>(a, true);
        }

        public void Iniciar()
        {
            Ler();
            relogio = new Timer(delegate { Ler(); Vigiar(); }, null, 1000, 1000);
            Vigiar();
        }

        void Vigiar()
        {
            if (fsw != null || !Directory.Exists(Pasta)) return;
            try
            {
                fsw = new FileSystemWatcher(Pasta, "*.json");
                fsw.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler h = delegate { ThreadPool.QueueUserWorkItem(delegate { Ler(); }); };
                fsw.Changed += h; fsw.Created += h; fsw.Deleted += h;
                fsw.Renamed += delegate { ThreadPool.QueueUserWorkItem(delegate { Ler(); }); };
                fsw.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Erro("vigiar sessões do claude", e); fsw = null; }
        }

        void Ler()
        {
            if (Interlocked.Exchange(ref lendo, 1) == 1) return;
            try
            {
                var vistas = new HashSet<string>();
                bool mudou = false, terminou = false;
                foreach (var kv in Arquivos())
                {
                    string arq = kv.Key;
                    bool linux = kv.Value;
                    object o;
                    try { o = Json.Parse(Caminhos.LerCompartilhado(arq)); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    string id = Json.Str(o, "sessionId");
                    int pid = (int)(Json.Num(o, "pid") ?? 0);
                    // Tarefa do claude-credito (paga pela chave): quem anima é o anel da API, não o do Claude
                    if (id == null || SessoesDaApi.Contem(id, true) || (pid > 0 && !(linux ? VivoNoLinux(pid) : Vivo(pid)))) continue;
                    vistas.Add(id);
                    string status = Json.Str(o, "status") ?? "idle";
                    var quando = Json.Data(o, "statusUpdatedAt") ?? Json.Data(o, "updatedAt") ?? DateTime.UtcNow;

                    string antes;
                    statusAnterior.TryGetValue(id, out antes);
                    if (antes != status)
                    {
                        if ((antes == "busy" || antes == "waiting") && status == "idle") terminou = true;
                        statusAnterior[id] = status;
                    }

                    lock (Estado.Trava)
                    {
                        Sessao s;
                        if (!Estado.Claude.Sessoes.TryGetValue(id, out s))
                        {
                            s = new Sessao { Id = id };
                            Estado.Claude.Sessoes[id] = s;
                            mudou = true;
                        }
                        s.Pasta = Json.Str(o, "cwd") ?? s.Pasta;
                        s.Nome = Json.Str(o, "name");
                        s.Origem = Json.Str(o, "entrypoint");
                        s.PorHook = true;
                        Atividade novo;
                        if (status == "busy") novo = Atividade.Trabalhando;
                        else if (status == "waiting") novo = Atividade.Aguardando;
                        else novo = antes == "busy" || antes == "waiting" || s.Estado == Atividade.Concluida ? Atividade.Concluida : Atividade.Ociosa;
                        if (s.Estado != novo) { s.Estado = novo; mudou = true; }
                        s.Ultima = quando;
                    }
                }
                lock (Estado.Trava)
                {
                    var sair = new List<string>();
                    foreach (var kv in Estado.Claude.Sessoes) if (kv.Value.PorHook && !vistas.Contains(kv.Key)) sair.Add(kv.Key);
                    foreach (var k in sair) { Estado.Claude.Sessoes.Remove(k); statusAnterior.Remove(k); mudou = true; }
                }
                if (mudou) Estado.Avisar();
                if (terminou)
                {
                    var h = FimDeTurno;
                    if (h != null) h();
                }
            }
            catch (Exception e) { Log.Erro("ler sessões do claude", e); }
            finally { lendo = 0; }
        }

        // O arquivo fica para trás quando o Claude Code fecha à força; confere o processo a cada 10 s
        bool Vivo(int pid)
        {
            string k = "w" + pid;
            DateTime visto;
            if (vivoConferido.TryGetValue(k, out visto) && (DateTime.UtcNow - visto).TotalSeconds < 10) return true;
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    if (p.HasExited) { vivoConferido.Remove(k); return false; }
                }
                vivoConferido[k] = DateTime.UtcNow;
                return true;
            }
            catch (ArgumentException) { vivoConferido.Remove(k); return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { vivoConferido[k] = DateTime.UtcNow; return true; } // sem acesso, mas existe
        }

        // O pid do registro do WSL é do Linux: vivo se /proc/<pid> existe na distro (só chamado com ela ligada)
        bool VivoNoLinux(int pid)
        {
            string k = "l" + pid;
            DateTime visto;
            if (vivoConferido.TryGetValue(k, out visto) && (DateTime.UtcNow - visto).TotalSeconds < 10) return true;
            string proc = ClaudeLocal.NaDistro("/proc/" + pid);
            bool vivo;
            try { vivo = proc != null && Directory.Exists(proc); }
            catch { vivo = false; }
            if (vivo) vivoConferido[k] = DateTime.UtcNow;
            else vivoConferido.Remove(k);
            return vivo;
        }

        public void Dispose()
        {
            if (relogio != null) relogio.Dispose();
            if (fsw != null) fsw.Dispose();
        }
    }
}
