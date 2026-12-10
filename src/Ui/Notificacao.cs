using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Pulso
{
    // Notificação do Windows de versão nova, com botões (pedido do dono, 10/12/2026: a proposta B). O balão do ícone da
    // bandeja já virava notificação, mas sem botão e com o "i" azul do Windows; esta é a notificação de verdade
    // (ToastNotification). O csc do .NET Framework 4.8 não traz o WinRT pronto, então as interfaces são chamadas direto
    // pela tabela de métodos de cada objeto.
    // Um app fora da Loja só notifica com um AppUserModelID registrado: ele fica em
    // HKCU\Software\Classes\AppUserModelId\LucasDias777.Pulso, com o nome e o ícone do cabeçalho. Os botões e o clique
    // abrem um endereço pulso:… (protocolo em HKCU\Software\Classes\pulso), que chama o Pulso.exe; ele repassa o pedido ao
    // Pulso aberto (Programa.Main). Assim o clique funciona também depois, na central de notificações.
    static class NotificacaoDoWindows
    {
        public const string Aumid = "LucasDias777.Pulso";
        public const string Protocolo = "pulso:";
        const string ChaveAumid = @"Software\Classes\AppUserModelId\" + Aumid;
        const string ChaveProtocolo = @"Software\Classes\pulso";

        // O número no nome troca a imagem quando o desenho do logo mudar
        static string Logo { get { return Path.Combine(Caminhos.Dados, "notificacao-1.png"); } }

        // Nome e ícone do cabeçalho, e o protocolo pulso: apontando para o Pulso instalado. Roda ao instalar e a cada
        // notificação (barato, e conserta o registro se o Pulso mudou de lugar)
        public static void Registrar()
        {
            string exe = Instalacao.ExeOficial;
            Caminhos.Garantir();
            if (!File.Exists(Logo)) GravarLogo();
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveAumid))
            {
                k.SetValue("DisplayName", "Pulso");
                k.SetValue("IconUri", Logo);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveProtocolo))
            {
                k.SetValue("", "URL:Pulso");
                k.SetValue("URL Protocol", "");
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveProtocolo + @"\DefaultIcon")) k.SetValue("", "\"" + exe + "\",0");
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveProtocolo + @"\shell\open\command")) k.SetValue("", "\"" + exe + "\" \"%1\"");
        }

        public static void Remover()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(ChaveAumid, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(ChaveProtocolo, false); } catch { }
        }

        static void GravarLogo()
        {
            using (var b = new Bitmap(96, 96, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);
                    Glifos.Logo(g, 0, 0, 96, Glifos.ArcoDoLogo);
                }
                string tmp = Logo + ".tmp";
                b.Save(tmp, ImageFormat.Png);
                if (File.Exists(Logo)) File.Delete(Logo);
                File.Move(tmp, Logo);
            }
        }

        // A de versão nova: o logo, a versão e os botões Instalar agora e Depois; clicar no corpo abre Configurações em
        // Atualizações. Falso = o Windows não aceitou (notificações do Pulso desligadas, Windows sem suporte): quem chama
        // mostra o balão de antes
        public static bool MostrarAtualizacao(Novidade n)
        {
            try { Registrar(); }
            catch (Exception e) { Log.Erro("registrar a notificação do Windows", e); return false; }
            string titulo = n != null && n.Versao != null ? "Pulso {0} disponível".T(n.Versao) : "Versão nova do Pulso".T();
            string texto = "Você está na {0}. Instalar leva alguns segundos e mantém as configurações.".T(Instalacao.Versao);
            // Botão verde (o "Success" do Windows) só existe no Windows 11
            bool cor = Environment.OSVersion.Version.Build >= 22000;
            var x = new StringBuilder();
            x.Append("<toast launch=\"").Append(Protocolo).Append("atualizacoes\" activationType=\"protocol\"").Append(cor ? " useButtonStyle=\"true\"" : "").Append(">");
            x.Append("<visual><binding template=\"ToastGeneric\">");
            x.Append("<text>").Append(Esc(titulo)).Append("</text>");
            x.Append("<text>").Append(Esc(texto)).Append("</text>");
            x.Append("<image placement=\"appLogoOverride\" src=\"").Append(Esc(new Uri(Logo).AbsoluteUri)).Append("\"/>");
            x.Append("</binding></visual><actions>");
            x.Append("<action content=\"").Append(Esc("Instalar agora".T())).Append("\" activationType=\"protocol\" arguments=\"").Append(Protocolo).Append("atualizar\"")
                .Append(cor ? " hint-buttonStyle=\"Success\"" : "").Append("/>");
            x.Append("<action content=\"").Append(Esc("Depois".T())).Append("\" activationType=\"system\" arguments=\"dismiss\"/>");
            x.Append("</actions></toast>");
            return Mostrar(x.ToString());
        }

        static string Esc(string s) { return SecurityElement.Escape(s ?? ""); }

        // ---------- WinRT pela tabela de métodos ----------
        [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string texto, int tamanho, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classe, [In] ref Guid iid, out IntPtr fabrica);
        [DllImport("combase.dll")] static extern int RoActivateInstance(IntPtr classe, out IntPtr instancia);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComTexto(IntPtr eu, IntPtr texto);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComTextoSaida(IntPtr eu, IntPtr texto, out IntPtr saida);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComObjeto(IntPtr eu, IntPtr objeto);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComObjetoSaida(IntPtr eu, IntPtr objeto, out IntPtr saida);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComInteiroSaida(IntPtr eu, out int saida);

        static readonly Guid IXmlDocumentIO = new Guid("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
        static readonly Guid IXmlDocument = new Guid("F7F3A506-1E87-42D6-BCFB-B8C809FA5494");
        static readonly Guid IToastNotificationFactory = new Guid("04124B20-82C6-4229-B109-FD9ED4662B53");
        static readonly Guid IToastNotificationManagerStatics = new Guid("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");

        // Método n da tabela do objeto. 0 a 5 são de IUnknown e IInspectable; os da interface começam no 6
        static T Metodo<T>(IntPtr objeto, int n) where T : class
        {
            IntPtr tabela = Marshal.ReadIntPtr(objeto);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(tabela, n * IntPtr.Size), typeof(T)) as T;
        }

        static void Checar(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        // XmlDocument.LoadXml → ToastNotification(xml) → ToastNotificationManager.CreateToastNotifier(AUMID).Show
        static bool Mostrar(string xml)
        {
            var objetos = new List<IntPtr>();
            var textos = new List<IntPtr>();
            Func<string, IntPtr> H = s =>
            {
                IntPtr h;
                Checar(WindowsCreateString(s, s.Length, out h));
                textos.Add(h);
                return h;
            };
            Func<IntPtr, Guid, IntPtr> Qi = (o, iid) =>
            {
                IntPtr r;
                Checar(Marshal.QueryInterface(o, ref iid, out r));
                objetos.Add(r);
                return r;
            };
            Func<string, Guid, IntPtr> Fabrica = (classe, iid) =>
            {
                IntPtr f;
                Checar(RoGetActivationFactory(H(classe), ref iid, out f));
                objetos.Add(f);
                return f;
            };
            string etapa = "XmlDocument";
            try
            {
                IntPtr doc;
                Checar(RoActivateInstance(H("Windows.Data.Xml.Dom.XmlDocument"), out doc));
                objetos.Add(doc);
                IntPtr io = Qi(doc, IXmlDocumentIO);
                etapa = "LoadXml";
                Checar(Metodo<ComTexto>(io, 6)(io, H(xml)));
                IntPtr conteudo = Qi(doc, IXmlDocument);

                etapa = "CreateToastNotification";
                IntPtr fabrica = Fabrica("Windows.UI.Notifications.ToastNotification", IToastNotificationFactory);
                IntPtr toast;
                Checar(Metodo<ComObjetoSaida>(fabrica, 6)(fabrica, conteudo, out toast));
                objetos.Add(toast);

                etapa = "CreateToastNotifier";
                IntPtr gerente = Fabrica("Windows.UI.Notifications.ToastNotificationManager", IToastNotificationManagerStatics);
                IntPtr notificador;
                Checar(Metodo<ComTextoSaida>(gerente, 7)(gerente, H(Aumid), out notificador));
                objetos.Add(notificador);
                // 0 = ligada. Para um app registrado só pelo AppUserModelId o Windows não responde ("Elemento não
                // encontrado", visto em 10/12/2026): sem resposta, mostra assim mesmo
                int situacao;
                if (Metodo<ComInteiroSaida>(notificador, 8)(notificador, out situacao) == 0 && situacao != 0)
                {
                    Log.Info("notificação do Windows desligada para o Pulso (" + situacao + ")");
                    return false;
                }
                etapa = "Show";
                Checar(Metodo<ComObjeto>(notificador, 6)(notificador, toast));
                return true;
            }
            catch (Exception e) { Log.Erro("notificação do Windows (" + etapa + ")", e); return false; }
            finally
            {
                for (int i = objetos.Count - 1; i >= 0; i--) if (objetos[i] != IntPtr.Zero) Marshal.Release(objetos[i]);
                foreach (var h in textos) WindowsDeleteString(h);
            }
        }
    }
}
