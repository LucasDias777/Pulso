using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime;
using System.Text;
using System.Threading;

namespace Pulso
{
    // Acompanha arquivos .jsonl que crescem (registros de sessão) e entrega cada linha nova assim que é gravada.
    // FileSystemWatcher avisa na hora; como o Windows atrasa a data/tamanho de arquivo mantido aberto por quem
    // escreve, os arquivos "quentes" também são conferidos abrindo o arquivo a cada intervalo curto.
    // A posição inicial de cada arquivo pode vir de fora (índice salvo): assim o atrasado é lido uma vez só.
    class Seguidor : IDisposable
    {
        readonly string raiz;
        readonly Action<string, string> aoLinha;
        readonly Func<string, DateTime, long, long?> posicaoInicial; // (arquivo, modificado UTC, tamanho) → posição; nulo = fim
        readonly object trava = new object();
        readonly Dictionary<string, long> posicao = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, DateTime> quente = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        FileSystemWatcher fsw;
        Timer conferir, varrer;
        readonly TimeSpan janelaQuente;
        bool ativo;

        public const int IntervaloMs = 350;
        const int Bloco = 8 * 1024 * 1024;

        public event Action EmDia;      // terminou de ler o atrasado da partida
        public event Action Recuperou;  // leu o atrasado de uma pasta que só ficou à mão depois do EmDia (ver Varrer)
        public bool EstaEmDia { get; private set; }

        // Pasta dentro do WSL (ver ClaudeLocal): o vigia do Windows não recebe aviso de lá, e com a distro desligada nada é
        // aberto, porque abrir a ligaria. Sem vigia, a varredura mais curta acha os arquivos novos
        public Func<bool> Acessivel;
        public bool SemVigia;
        bool varreu;                    // já houve uma varredura com a pasta à mão
        public bool Varreu { get { return varreu; } }
        int recuperar;                  // e ela veio depois do EmDia: avisa Recuperou quando o atrasado for lido

        bool PodeLer { get { return Acessivel == null || Acessivel(); } }

        public Seguidor(string raiz, Action<string, string> aoLinha, TimeSpan janelaQuente, Func<string, DateTime, long, long?> posicaoInicial = null)
        {
            this.raiz = raiz;
            this.aoLinha = aoLinha;
            this.janelaQuente = janelaQuente;
            this.posicaoInicial = posicaoInicial;
        }

        public void Iniciar()
        {
            ativo = true;
            Varrer(true);
            TentarVigiar();
            conferir = new Timer(delegate { Conferir(); }, null, 50, SemVigia ? 1000 : IntervaloMs);
            int v = SemVigia ? 10000 : 20000;
            varrer = new Timer(delegate { Varrer(false); TentarVigiar(); }, null, v, v);
        }

        public Dictionary<string, long> Posicoes()
        {
            lock (trava) return new Dictionary<string, long>(posicao, StringComparer.OrdinalIgnoreCase);
        }

        void TentarVigiar()
        {
            if (SemVigia || fsw != null || !PodeLer || !Directory.Exists(raiz)) return;
            try
            {
                // Na grafia da varredura (o DirectoryInfo troca o nome curto 8.3 pelo longo; o vigia, não): com grafias
                // diferentes o mesmo arquivo ganhava duas posições e era lido duas vezes
                fsw = new FileSystemWatcher(new DirectoryInfo(raiz).FullName, "*.jsonl");
                fsw.IncludeSubdirectories = true;
                fsw.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                fsw.InternalBufferSize = 64 * 1024;
                FileSystemEventHandler h = delegate(object s, FileSystemEventArgs e) { Esquentar(e.FullPath, e.ChangeType == WatcherChangeTypes.Created); };
                fsw.Changed += h;
                fsw.Created += h;
                fsw.Error += delegate { Log.Info("watcher estourou o buffer em " + raiz + "; varrendo"); Varrer(false); };
                fsw.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Erro("vigiar " + raiz, e); fsw = null; }
        }

        void Esquentar(string arq, bool novo)
        {
            lock (trava)
            {
                if (novo && !posicao.ContainsKey(arq)) posicao[arq] = 0;
                quente[arq] = DateTime.UtcNow;
            }
            ThreadPool.QueueUserWorkItem(delegate { Conferir(); });
        }

        // Descobre arquivos (se o watcher perder algum) e marca os recém-alterados como quentes.
        void Varrer(bool inicial)
        {
            if (!PodeLer || !Directory.Exists(raiz)) return;
            // Pasta que só ficou à mão agora (a distro do WSL ligou depois do Pulso, ou o Claude Code foi instalado com ele
            // aberto): vale como a varredura da partida, com as posições do índice salvo. Sem isso os arquivos das últimas
            // 2 h eram lidos de novo do começo e o custo deles entrava duas vezes
            bool primeira = !varreu;
            varreu = true;
            if (primeira && !inicial && EstaEmDia) inicial = true;
            else primeira = false;
            try
            {
                var limite = DateTime.UtcNow - (inicial ? janelaQuente : TimeSpan.FromHours(2));
                var vistos = SemVigia ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                foreach (var f in new DirectoryInfo(raiz).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
                {
                    if (vistos != null) vistos.Add(f.FullName);
                    DateTime mod = f.LastWriteTimeUtc;
                    lock (trava) { if (posicao.ContainsKey(f.FullName) && (mod < limite || quente.ContainsKey(f.FullName))) continue; }
                    // Tamanho do diretório pode estar atrasado em arquivo aberto; nos recentes, pergunta ao arquivo
                    long tam = mod >= limite ? TamanhoReal(f.FullName, f.Length) : f.Length;
                    lock (trava)
                    {
                        if (!posicao.ContainsKey(f.FullName))
                        {
                            long? ini = null;
                            if (inicial && posicaoInicial != null) ini = posicaoInicial(f.FullName, mod, tam);
                            // Sem índice: arquivo de antes da partida começa do fim; o que surgiu depois, do começo
                            long pos = ini.HasValue ? Math.Min(ini.Value, tam) : (inicial || mod < limite ? tam : 0);
                            posicao[f.FullName] = pos;
                            if (pos < tam || (!inicial && mod >= limite)) quente[f.FullName] = DateTime.UtcNow;
                        }
                        else if (mod >= limite && !quente.ContainsKey(f.FullName)) quente[f.FullName] = mod;
                    }
                }
                // Sem vigia, arquivo apagado só se nota aqui: a posição dele sai, para o índice salvo não crescer à toa
                // (o índice confere com File.Exists, que no WSL custaria uma ida à distro por arquivo)
                if (vistos != null)
                    lock (trava)
                        foreach (var k in new List<string>(posicao.Keys))
                            if (!vistos.Contains(k)) { posicao.Remove(k); quente.Remove(k); }
            }
            catch (Exception e) { Log.Erro("varrer " + raiz, e); }
            if (primeira) Interlocked.Exchange(ref recuperar, 1); // depois de marcar tudo: o Conferir seguinte lê o atrasado
        }

        static long TamanhoReal(string arq, long padrao)
        {
            try
            {
                using (var fs = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return fs.Length;
            }
            catch { return padrao; }
        }

        int conferindo;

        void Conferir()
        {
            if (!ativo || Interlocked.Exchange(ref conferindo, 1) == 1) return;
            try
            {
                bool avisar = Interlocked.Exchange(ref recuperar, 0) == 1; // antes de pegar a lista, que já tem o atrasado
                List<string> lista;
                lock (trava)
                {
                    var corte = DateTime.UtcNow - janelaQuente;
                    lista = new List<string>();
                    var frios = new List<string>();
                    foreach (var kv in quente)
                    {
                        if (kv.Value < corte) frios.Add(kv.Key);
                        else lista.Add(kv.Key);
                    }
                    foreach (var f in frios) quente.Remove(f);
                }
                if (lista.Count > 0 && PodeLer) foreach (var arq in lista) LerNovo(arq);
                if (!EstaEmDia)
                {
                    EstaEmDia = true;
                    var h = EmDia;
                    if (h != null) h();
                    LiberarMemoria();
                }
                else if (avisar)
                {
                    var h = Recuperou;
                    if (h != null) h();
                    LiberarMemoria();
                }
            }
            finally { conferindo = 0; }
        }

        // O atrasado passa por blocos de 8 MB, que vão para o heap de objetos grandes, que o .NET não compacta sozinho:
        // sem compactar, o Pulso ficava com ~150 MB depois de reler o histórico, em vez de ~60
        static void LiberarMemoria()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
        }

        // Lê do ponto salvo até o fim, em blocos (o atrasado da primeira vez pode ter centenas de MB)
        void LerNovo(string arq)
        {
            long pos;
            lock (trava) { if (!posicao.TryGetValue(arq, out pos)) pos = 0; }
            try
            {
                using (var fs = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long tam = fs.Length;
                    if (tam < pos) pos = 0; // arquivo foi reescrito
                    while (pos < tam && ativo)
                    {
                        fs.Seek(pos, SeekOrigin.Begin);
                        int pedir = (int)Math.Min(Bloco, tam - pos);
                        var buf = new byte[pedir];
                        int lidos = 0;
                        while (lidos < pedir)
                        {
                            int n = fs.Read(buf, lidos, pedir - lidos);
                            if (n <= 0) break;
                            lidos += n;
                        }
                        if (lidos == 0) break;
                        int ultimoFim = Array.LastIndexOf(buf, (byte)'\n', lidos - 1);
                        if (ultimoFim < 0)
                        {
                            // Linha maior que o bloco: só avança se o arquivo já tem mais que isso
                            if (pedir < Bloco) break;
                            pos += lidos;
                            lock (trava) posicao[arq] = pos;
                            continue;
                        }
                        string texto = Encoding.UTF8.GetString(buf, 0, ultimoFim);
                        pos += ultimoFim + 1;
                        lock (trava) { posicao[arq] = pos; quente[arq] = DateTime.UtcNow; }
                        foreach (var linha in texto.Split('\n'))
                        {
                            string l = linha.TrimEnd('\r');
                            if (l.Length == 0) continue;
                            try { aoLinha(arq, l); }
                            catch (Exception e) { Log.Erro("linha de " + Path.GetFileName(arq), e); }
                        }
                    }
                }
            }
            // No WSL o erro pode ser só a distro desligando: a posição fica, e a varredura tira a de arquivo que sumiu mesmo
            catch (FileNotFoundException) { lock (trava) { quente.Remove(arq); if (!SemVigia) posicao.Remove(arq); } }
            catch (DirectoryNotFoundException) { lock (trava) { quente.Remove(arq); if (!SemVigia) posicao.Remove(arq); } }
            catch (IOException) { }
        }

        // Últimas linhas completas de um arquivo (para achar o estado mais recente na partida)
        public static List<string> Cauda(string arq, int maxBytes)
        {
            var r = new List<string>();
            try
            {
                using (var fs = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long ini = Math.Max(0, fs.Length - maxBytes);
                    fs.Seek(ini, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - ini];
                    int lidos = 0;
                    while (lidos < buf.Length)
                    {
                        int n = fs.Read(buf, lidos, buf.Length - lidos);
                        if (n <= 0) break;
                        lidos += n;
                    }
                    string t = Encoding.UTF8.GetString(buf, 0, lidos);
                    var partes = t.Split('\n');
                    for (int i = ini > 0 ? 1 : 0; i < partes.Length; i++)
                    {
                        string l = partes[i].TrimEnd('\r');
                        if (l.Length > 0) r.Add(l);
                    }
                }
            }
            catch { }
            return r;
        }

        public void Dispose()
        {
            ativo = false;
            if (fsw != null) { fsw.EnableRaisingEvents = false; fsw.Dispose(); }
            if (conferir != null) conferir.Dispose();
            if (varrer != null) varrer.Dispose();
        }
    }
}
