Imports System.Configuration
Imports System.Data.Common

' ============================================================================
' Conexao com o banco de dados: FONTE UNICA.
'
' Usuario, senha e nome do banco ficam SO na connectionString "nascomercio" do
' app.config (senha criptografada, do mesmo jeito que o cAcessoBD le).
'
' Tudo no sistema que precisa desses dados passa por aqui:
'  - backup na nuvem e scripts da atualizacao (ConnectionString);
'  - botoes antigos "Backup"/"Restore" da tela Backup (Usuario/Senha/NomeBanco);
'  - relatorios e TableAdapters do nascomercioDataSet, que usam
'    My.Settings.nascomercioConnectionString: essa configuracao e preenchida em
'    tempo de execucao a partir daqui (ver MySettings logo abaixo). Por isso a
'    "nascomercio.My.MySettings.nascomercioConnectionString" do app.config NAO
'    precisa (e nao deve) ter senha.
'
' As antigas chaves BD_USUARIO, BD_SENHA e BD_NOMEBANCO do app.config nao sao
' mais usadas (se ainda existirem no config de uma loja, sao ignoradas).
' ============================================================================
Friend Module ConexaoBanco

    ''' <summary>Connection string "nascomercio" com a senha ja descriptografada.</summary>
    Public Function ConnectionString() As String
        Return Montar().ConnectionString
    End Function

    ''' <summary>
    ''' Mesma conexao, no formato usado pelos relatorios/TableAdapters
    ''' (My.Settings.nascomercioConnectionString): sem pool, como era antes.
    ''' </summary>
    Public Function ConnectionStringRelatorios() As String
        Dim b As DbConnectionStringBuilder = Montar()
        b("Pooling") = "false"
        Return b.ConnectionString
    End Function

    Public Function Usuario() As String
        Return Valor(Montar(), "User ID", "UserID", "Uid", "User", "Username", "User name")
    End Function

    Public Function Senha() As String
        Return Valor(Montar(), "Password", "Pwd")
    End Function

    Public Function NomeBanco() As String
        Return Valor(Montar(), "Database", "Initial Catalog")
    End Function

    Private Function Montar() As DbConnectionStringBuilder
        Dim item As ConnectionStringSettings = ConfigurationManager.ConnectionStrings("nascomercio")
        If item Is Nothing OrElse String.IsNullOrEmpty(item.ConnectionString) Then
            Throw New ConfigurationErrorsException("A conexao ""nascomercio"" nao esta no app.config (connectionStrings).")
        End If

        Dim b As New DbConnectionStringBuilder()
        b.ConnectionString = item.ConnectionString

        For Each chave As String In New String() {"Password", "Pwd"}
            If b.ContainsKey(chave) Then
                Dim cripto As New ncComum.criptografia()
                b(chave) = Split(cripto.Descriptografar(b(chave).ToString()), vbNullChar)(0)
            End If
        Next

        Return b
    End Function

    Private Function Valor(ByVal b As DbConnectionStringBuilder, ByVal ParamArray nomes As String()) As String
        For Each nome As String In nomes
            Dim v As Object = Nothing
            If b.TryGetValue(nome, v) AndAlso v IsNot Nothing Then
                Return v.ToString()
            End If
        Next

        Return String.Empty
    End Function

End Module

Namespace My

    Partial Friend NotInheritable Class MySettings

        ' Assim que as configuracoes sao carregadas, troca a nascomercioConnectionString
        ' do app.config (sem senha) pela conexao "nascomercio" com a senha certa.
        ' Vale para todos os relatorios e TableAdapters do nascomercioDataSet.
        Private Sub ConexaoUnica_SettingsLoaded(ByVal sender As Object, ByVal e As System.Configuration.SettingsLoadedEventArgs) Handles MyBase.SettingsLoaded
            Try
                Me("nascomercioConnectionString") = ConexaoBanco.ConnectionStringRelatorios()
            Catch
                ' Sem a conexao "nascomercio" o sistema nem abre; aqui so nao derruba.
            End Try
        End Sub

    End Class

End Namespace
