Imports System.Configuration

Namespace My
    ' The following events are available for MyApplication:
    ' Startup: Raised when the application starts, before the startup form is created.
    ' Shutdown: Raised after all application forms are closed.  This event is not raised if the application terminates abnormally.
    ' UnhandledException: Raised if the application encounters an unhandled exception.
    ' StartupNextInstance: Raised when launching a single-instance application and the application is already active. 
    ' NetworkAvailabilityChanged: Raised when the network connection is connected or disconnected.
    Partial Friend Class MyApplication

        ' Roda ANTES de criar a tela principal (e o login):
        '  1. Atualizacao automatica (NasAtualizacao.VerificadorAtualizacao): se existir
        '     versao nova publicada na nuvem, pergunta/baixa/confere e entrega para o
        '     NasAtualizador.exe, que troca os arquivos e abre o sistema de novo. Nesse
        '     caso este sistema fecha aqui mesmo (e.Cancel = True).
        '  2. Scripts do banco que vieram nesta versao e ainda nao rodaram nesta loja
        '     (NasAtualizacao.ExecutorScriptsBD).
        ' Nenhum dos dois impede o sistema de abrir: qualquer problema vai para o log
        ' (pasta do sistema\atualizacao\atualizacao.log).
        '
        ' app.config (todas opcionais):
        '   AtualizacaoUrlBase      vazio = servidor padrao da Nascom (S3); DESATIVADO = desliga
        '   AtualizacaoCanal        producao (padrao) ou teste (lojas piloto)
        '   AtualizacaoScriptsBanco NAO = nao roda os scripts do banco neste computador
        Private Sub MyApplication_Startup(ByVal sender As Object, ByVal e As Microsoft.VisualBasic.ApplicationServices.StartupEventArgs) Handles Me.Startup
            Dim argumentos As String() = New String(e.CommandLine.Count - 1) {}
            e.CommandLine.CopyTo(argumentos, 0)

            ' Tudo que usa a NasAtualizacao.dll fica em metodos separados (NoInlining): se a
            ' DLL estiver faltando numa instalacao, o erro acontece DENTRO do Try e o
            ' sistema abre normalmente, em vez de fechar ja na abertura.
            Try
                If VerificarAtualizacao(argumentos) Then
                    ' O NasAtualizador assumiu: fecha para ele poder trocar os arquivos.
                    e.Cancel = True
                    Return
                End If
            Catch ex As Exception
                ' sem NasAtualizacao.dll (ou erro inesperado): segue sem atualizar
            End Try

            If UCase(Trim(ConfigurationManager.AppSettings("AtualizacaoScriptsBanco"))) <> "NAO" Then
                Try
                    ExecutarScriptsBanco()
                Catch ex As Exception
                    ' sem NasAtualizacao.dll (ou erro inesperado): segue sem rodar scripts
                End Try
            End If
        End Sub

        <System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Function VerificarAtualizacao(ByVal argumentos As String()) As Boolean
            Return NasAtualizacao.VerificadorAtualizacao.VerificarNaAbertura(argumentos,
                    ConfigurationManager.AppSettings("AtualizacaoUrlBase"),
                    ConfigurationManager.AppSettings("AtualizacaoCanal"))
        End Function

        <System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
        Private Sub ExecutarScriptsBanco()
            NasAtualizacao.ExecutorScriptsBD.ExecutarNaAbertura(MontarConexaoScripts(),
                NasAtualizacao.VerificadorAtualizacao.VersaoDoSistema().ToString())
        End Sub

        ' Mesma connection string do sistema (app.config, "nascomercio"), com a senha
        ' descriptografada do mesmo jeito do cAcessoBD (igual ao MontarConexaoBackup do
        ' mdiPrincipal -- aqui a tela principal ainda nao existe).
        Private Function MontarConexaoScripts() As String
            Dim conexao As String = ConfigurationManager.ConnectionStrings("nascomercio").ConnectionString
            Dim builder As New System.Data.Common.DbConnectionStringBuilder()
            builder.ConnectionString = conexao

            If builder.ContainsKey("Password") Then
                Dim cripto As New ncComum.criptografia()
                Dim senhaCripto As String = builder("Password").ToString()
                builder("Password") = Split(cripto.Descriptografar(senhaCripto), vbNullChar)(0)
            End If

            Return builder.ConnectionString
        End Function

    End Class
End Namespace
