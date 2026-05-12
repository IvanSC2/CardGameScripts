using UnityEngine;
using Unity.Netcode;
using Unity.Services.Core;
using Unity.Services.Authentication;
using Unity.Services.Multiplayer;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Unity.Services.CloudCode;
using Unity.Services.CloudSave;
using UnityEngine.UI;

public class SessionNetworkManager : MonoBehaviour
{
    public static SessionNetworkManager Instance;

    public ISession currentSession;
    private CancellationTokenSource matchmakingCts;
    public Button bLeave;
    private async void Awake()
    {
        if (Instance == null) { Instance = this; DontDestroyOnLoad(gameObject); }
        else { Destroy(gameObject); return; }

        try
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                Debug.Log("[1/3] Inicializando UGS...");
                InitializationOptions options = new InitializationOptions();
#if UNITY_EDITOR
                
                options.SetProfile("Jugador_" + System.Guid.NewGuid().ToString().Substring(0, 6));

#endif

                await UnityServices.InitializeAsync(options);
                Debug.Log("[2/3] UGS Inicializado correctamente.");
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                Debug.Log($"[3/3] Autenticado en la nube. PlayerID: {AuthenticationService.Instance.PlayerId}");

                if (TopBarUI.Instance != null) await TopBarUI.Instance.CargarEconomiaNube();
                await SincronizarNoAds();
            }
        }
        catch (System.Exception e) { Debug.LogError($"Error grave al arrancar UGS: {e.Message}"); }
    }

    // =========================================================================
    // 1. HOST: CREAR LA SALA PRIVADA Y PUBLICARLA EN CLOUD SAVE
    // =========================================================================
    public async Task<string> CrearSalaPrivada(int maxPlayers, int entryFee, int prizeTotal, int difficulty, int turnTime)
    {

        if (currentSession != null)
        {
            Debug.LogWarning("⚠️ Se ha detectado una sesión previa sin cerrar. Destruyéndola antes de crear una nueva...");
            AbandonarSala();
            // Esperamos un momento para que los recursos se liberen en Unity Cloud
            await Task.Delay(500);
        }

        try
        {
            var sessionOptions = new SessionOptions
            {
                MaxPlayers = maxPlayers,
                IsPrivate = true
            }.WithRelayNetwork(); // Forzamos el túnel Relay para el Host

            string roomName = System.Guid.NewGuid().ToString();
            currentSession = await MultiplayerService.Instance.CreateOrJoinSessionAsync(roomName, sessionOptions);

            string codigoGenerado = currentSession.Code;
            if (currentSession.IsHost)
            {
                string jsonPayload = $"{{\"joinCode\":\"{codigoGenerado}\", \"price\":{entryFee}, \"prize\":{prizeTotal}}}";

                var argumentos = new Dictionary<string, object>
                {
                    { "payload", jsonPayload }
                };

                try
                {
                    Debug.Log($"[CLOUD] Enviando paquete Trojan Horse para la sala: {codigoGenerado}");
                    await CloudCodeService.Instance.CallEndpointAsync("PublishLobbyPreview", argumentos);
                    Debug.Log($"[CLOUD] ¡Éxito! Script JS ejecutado y barrera superada.");
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"[CLOUD-ERROR] Falló la ejecución: {ex.Message}");
                }

                if (!NetworkManager.Singleton.IsServer)
                {
                    NetworkManager.Singleton.StartHost();
                }
            }

            return codigoGenerado;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Error general al crear la sala: {e.Message}");
            return null;
        }
    }

    // =========================================================================
    // 2. CLIENTE (SEARCH): PREVISUALIZAR SIN ENSUCIAR EL LOBBY
    // =========================================================================

    [System.Serializable]
    public class LobbyMetadata { public int entryPrice; public int totalPrize; public long creationTimestamp; }

    public async Task<(int fee, int prize)> PrevisualizarSalaExterna(string joinCode)
    {
        try
        {
            string cleanCode = joinCode.Trim().ToUpper();
            Debug.Log($"[CLOUD] Buscando sala: '{cleanCode}'");

            var queryResult = await CloudSaveService.Instance.Data.Custom.LoadAllAsync(cleanCode);

            if (queryResult.TryGetValue("lobby_metadata", out var metaItem))
            {
                var settings = metaItem.Value.GetAs<LobbyMetadata>();
                Debug.Log($"[CLOUD] ¡Éxito! Precio: {settings.entryPrice}, Premio: {settings.totalPrize}");
                return (settings.entryPrice, settings.totalPrize);
            }

            Debug.LogWarning($"[CLOUD] La sala no tiene metadatos.");
            return (-1, -1);
        }
        catch (System.Exception e) { Debug.LogError($"Error leyendo nube: {e.Message}"); return (-1, -1); }
    }

    // =========================================================================
    // 3. CLIENTE (JOIN): CONFIRMAR Y ARRANCAR MOTOR NGO
    // =========================================================================
    public async Task<bool> RealizarUnionDefinitiva(string joinCode)
    {
        try
        {
            Debug.Log($"[JOIN] Iniciando unión definitiva a la sesión: {joinCode}");
            var joinOptions = new JoinSessionOptions();
            joinOptions.WithNetworkOptions(new NetworkOptions());

            currentSession = await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode, joinOptions);

            if (currentSession != null)
            {
                currentSession.Deleted += OnSessionDeleted;
                currentSession.SessionHostChanged += OnHostChanged;

                if (!NetworkManager.Singleton.IsClient && !NetworkManager.Singleton.IsServer)
                {
                    Debug.Log("[JOIN] Confirmado: Arrancando el motor NGO en modo Cliente...");
                    NetworkManager.Singleton.StartClient();
                }

                return true;
            }
            return false;
        }
        catch (SessionException e)
        {
            Debug.LogError($"Error al unirse definitivamente: {e.Message}");
            return false;
        }
    }

    // =========================================================================
    // 5. MATCHMAKING PÚBLICO (AUTORITATIVO POR TICKETS - UGS MATCHMAKER)
    // =========================================================================
    public async Task IniciarMatchmakingPublico(int feeFijo)
    {
        int premioTotal = feeFijo * 4;

        // --- ESCUDO ANTI-ZOMBIS (NUEVO) ---
        // Si Netcode se quedó encendido (memoria sucia) de una partida privada anterior,
        // lo forzamos a apagarse y le damos medio segundo a tu PC para liberar el puerto UDP.
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            Debug.Log("[RED] Limpiando puerto de red zombi antes de buscar...");
            NetworkManager.Singleton.Shutdown();
            await Task.Delay(500); 
        }

        // 1. Cancelamos búsquedas previas para liberar recursos
        matchmakingCts?.Cancel();
        matchmakingCts = new CancellationTokenSource(System.TimeSpan.FromSeconds(60));

        MenuLobbyUI lobbyUI = Object.FindFirstObjectByType<MenuLobbyUI>();

        try
        {
            Debug.Log("[MATCHMAKING] Iniciando emparejamiento por Tickets en la nube...");
            
            if (lobbyUI != null && lobbyUI.btnLeaveMatchmaking != null)
            {
                lobbyUI.btnLeaveMatchmaking.gameObject.SetActive(true);
            }

            var matchmakerOptions = new MatchmakerOptions { QueueName = "PublicQueue" };

            // Al usar .WithRelayNetwork(), la Nube encenderá el NetworkManager AUTOMÁTICAMENTE
            var sessionOptions = new SessionOptions
            {
                MaxPlayers = 4,
                IsPrivate = false
            }.WithRelayNetwork(); 

            // 3. EJECUCIÓN
            currentSession = await MultiplayerService.Instance.MatchmakeSessionAsync(
                matchmakerOptions, 
                sessionOptions, 
                matchmakingCts.Token
            );

            if (lobbyUI != null && lobbyUI.btnLeaveMatchmaking != null)
            {
                lobbyUI.btnLeaveMatchmaking.gameObject.SetActive(false);
            }

            currentSession.Deleted += OnSessionDeleted;
            currentSession.SessionHostChanged += OnHostChanged;

            // 5. Asignación de Roles (¡HEMOS BORRADO LOS START MANUALES QUE TE DI!)
            if (currentSession.IsHost)
            {
                Debug.Log("[MATCHMAKING] El Matchmaker te ha designado como HOST.");
                
                string jsonPayload = $"{{\"joinCode\":\"{currentSession.Code}\", \"price\":{feeFijo}, \"prize\":{premioTotal}}}";
                var argumentos = new Dictionary<string, object> { { "payload", jsonPayload } };
                try { await CloudCodeService.Instance.CallEndpointAsync("PublishLobbyPreview", argumentos); } catch { }
            }
            else
            {
                Debug.Log("[MATCHMAKING] El Matchmaker te ha designado como CLIENTE.");
            }
            
            // 6. Mostramos la interfaz del Lobby
            MenuManager.Instance.IniciarFlujoPublico();
            
        }
        catch (System.OperationCanceledException)
        {
            Debug.LogWarning("[MATCHMAKING] Búsqueda cancelada por el usuario o tiempo agotado.");
            if (MenuManager.Instance != null) MenuManager.Instance.MostrarHub();
        }
        catch (SessionException e)
        {
            Debug.LogError($"[MATCHMAKING-ERROR] Fallo crítico: {e.Message} ");
            AbandonarSala();
            if (MenuManager.Instance != null) MenuManager.Instance.MostrarHub();
        }
    }
    private async Task SincronizarNoAds()
    {
        var query = await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { "NoAdsOwned" });
        if (query.TryGetValue("NoAdsOwned", out var item))
        {
            bool tieneNoAds = item.Value.GetAs<bool>();
            PlayerPrefs.SetInt("NoAds", tieneNoAds ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
    // --- EVENTOS DE SEGURIDAD ---

   // --- EVENTOS DE SEGURIDAD ---

    private void OnSessionDeleted()
    {
        Debug.LogWarning("[SEGURIDAD] La sesión ha sido destruida por el Host. Saliendo...");
        ExpulsarAlHubPorCaidaHost();
    }

    private void OnHostChanged(string newHostId)
    {
        Debug.LogWarning("[SEGURIDAD] El Host original se ha desconectado en la fase de espera. Saliendo...");
        ExpulsarAlHubPorCaidaHost();
    }

    private void ExpulsarAlHubPorCaidaHost()
    {   
        Time.timeScale = 1f;
        // 1. Limpiamos la red, pasándole "true" para que no intente hablar con la nube muerta
        AbandonarSala(true);

        // 2. Si estamos en la mesa de cartas, forzamos la carga del Menú Principal
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu")
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }
        else
        {
            // Si ya estábamos en el menú, simplemente mostramos el Hub
            if (MenuManager.Instance != null) MenuManager.Instance.MostrarHub();
        }
    }
    // =========================================================================
    // 4. ABANDONAR / CANCELAR SALA
    // =========================================================================
    // =========================================================================
    // 4. ABANDONAR / CANCELAR SALA
    // =========================================================================
    // Le añadimos un parámetro opcional (por defecto es false para que los botones UI sigan funcionando igual)
    public async void AbandonarSala(bool sesionYaDestruidaExternamente = false)
    {
        matchmakingCts?.Cancel();
        if (currentSession != null)
        {
            currentSession.Deleted -= OnSessionDeleted;
            currentSession.SessionHostChanged -= OnHostChanged;

            try
            {
                // Si el aviso nos lo dio el Host, NO tocamos la nube, solo limpiamos.
                if (!sesionYaDestruidaExternamente)
                {
                    if (currentSession.IsHost)
                    {
                        try { /* await CloudSaveService.Instance.Data.Custom.DeleteAsync(currentSession.Code); */ }
                        catch { Debug.Log("Nota: CloudSave no pudo borrar la clave antigua."); }

                        await currentSession.AsHost().DeleteAsync();
                    }
                    else
                    {
                        await currentSession.LeaveAsync();
                    }
                }
            }
            catch (System.Exception e) 
            { 
                if (e.Message.Contains("lobby not found") || e.Message.Contains("404") || e.Message.Contains("dispose"))
                {
                    Debug.Log("[RED] Limpieza local completada sin errores de desincronización.");
                }
                else
                {
                    Debug.LogWarning($"Aviso al salir: {e.Message}"); 
                }
            }

            currentSession = null;
        }

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            NetworkManager.Singleton.Shutdown();
        }
    }

    private void OnTransportCrash()
    {
        Debug.LogError("🚨 [CHIVATO] ¡EL TRANSPORTE DE UNITY HA CHOCADO! El puerto UDP ya está en uso.");
    }

    private void OnDestroy()
    {
        AbandonarSala();
    }
}