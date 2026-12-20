using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Pulso
{
    static class Caminhos
    {
        public static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static readonly string Dados = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulso");

        public static string Config { get { return Path.Combine(Dados, "config.json"); } }
        public static string Estado { get { return Path.Combine(Dados, "estado.json"); } }
        public static string LogArquivo { get { return Path.Combine(Dados, "pulso.log"); } }

        // Pasta do usuário de onde sai a credencial e a conta do Claude Code: a do Windows, ou a de dentro do WSL quando o
        // Claude Code de lá é o usado (ver ClaudeLocal). Quem lê dela pergunta antes ClaudeLocal.Acessivel
        public static string ClaudeHome { get { return ClaudeLocal.HomePrincipal ?? Home; } }

        // Respeita CLAUDE_CONFIG_DIR / CODEX_HOME, como o próprio Claude Code e o Codex
        public static string ClaudeDir
        {
            get
            {
                string v = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return string.IsNullOrEmpty(v) ? Path.Combine(ClaudeHome, ".claude") : v;
            }
        }
        public static string ClaudeCredenciais { get { return Path.Combine(ClaudeDir, ".credentials.json"); } }
        // O do Claude Code do Windows (o Z.ai lê dele); barra de status e limites tratam os dois (Integracao.Lugares)
        public static string ClaudeSettings { get { return Path.Combine(ClaudeLocal.DirWindows, "settings.json"); } }
        // Conta logada (oauthAccount): fica em ~/.claude.json, fora da pasta .claude, ou dentro de CLAUDE_CONFIG_DIR
        public static string ClaudeConta
        {
            get
            {
                string v = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return Path.Combine(string.IsNullOrEmpty(v) ? ClaudeHome : v, ".claude.json");
            }
        }

        public static string CodexDir
        {
            get
            {
                string v = Environment.GetEnvironmentVariable("CODEX_HOME");
                return string.IsNullOrEmpty(v) ? Path.Combine(Home, ".codex") : v;
            }
        }
        public static string CodexSessoes { get { return Path.Combine(CodexDir, "sessions"); } }
        public static string CodexAuth { get { return Path.Combine(CodexDir, "auth.json"); } }

        public static void Garantir() { Directory.CreateDirectory(Dados); }

        static readonly object travaGravar = new object();

        // Escrita atômica: grava ao lado e troca, para um leitor nunca ver o arquivo pela metade.
        // Uma gravação por vez: leituras de threads diferentes salvam o mesmo arquivo pelo mesmo .tmp
        public static void GravarAtomico(string arq, string conteudo)
        {
            lock (travaGravar)
            {
                string tmp = arq + ".tmp";
                File.WriteAllText(tmp, conteudo, new UTF8Encoding(false));
                if (!File.Exists(arq)) { File.Move(tmp, arq); return; }
                try { File.Replace(tmp, arq, null); }
                catch (IOException)
                {
                    // Na pasta do WSL (\\wsl$) o File.Replace não existe ("Não há suporte para o pedido"); lá a troca por nome
                    // com substituição é o rename do Linux, que também é atômico
                    if (!MoveFileEx(tmp, arq, 1 /* MOVEFILE_REPLACE_EXISTING */)) throw;
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string de, string para, int opcoes);

        // Lê arquivo que outro processo mantém aberto para escrita
        public static string LerCompartilhado(string arq)
        {
            using (var fs = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                return sr.ReadToEnd();
        }
    }

    static class Log
    {
        static readonly object Trava = new object();
        const long Limite = 512 * 1024;

        public static void Info(string msg)
        {
            try
            {
                lock (Trava)
                {
                    string arq = Caminhos.LogArquivo;
                    var fi = new FileInfo(arq);
                    if (fi.Exists && fi.Length > Limite)
                    {
                        string velho = arq + ".1";
                        if (File.Exists(velho)) File.Delete(velho);
                        File.Move(arq, velho);
                    }
                    File.AppendAllText(arq, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" +
                        Thread.CurrentThread.ManagedThreadId + "] " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        public static void Erro(string onde, Exception e)
        {
            Info("ERRO " + onde + ": " + e.GetType().Name + ": " + e.Message);
        }
    }
}
