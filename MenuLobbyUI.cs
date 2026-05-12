using UnityEngine;
using TMPro;
using UnityEngine.UI;
using Unity.Netcode;

public class MenuLobbyUI : MonoBehaviour
{
    [Header("Panel: PRIVATE LOBBY (HOST)")]
    public TMP_Text txtCodigoGeneradoHost;
    public TMP_Text txtJugadoresHost;
    public TMP_Text txtPrecioLobbyHost;
    public TMP_Text txtPremioLobbyHost;
    public TMP_Text txtListaNombresHost;
    public Button btnStartHost;
    public Button btnLeaveHost;

    [Header("Panel: PRIVATE JOIN (Buscador)")]
    public TMP_InputField inputCodigoAmigo;

    [Header("Buscador - Información Lateral")]
    public GameObject panelInfoPartida;
    public TMP_Text txtDetalleJugadores;
    public TMP_Text txtDetalleFee;
    public TMP_Text txtDetallePrize;

    [Header("Panel: MATCHMAKING LOBBY")]
    public TMP_Text txtJugadoresMatchmaking;
    public TMP_Text txtPrecioLobbyMatchmaking;
    public TMP_Text txtPremioLobbyMatchmaking;
    public TMP_Text txtListaNombresMatchmaking;
    public Button btnLeaveMatchmaking;

    [Header("Buscador - Botones")]
    public Button btnSearch;
    public Button btnJoin;

    [Header("Panel: CLIENT LOBBY (Esperando)")]
    public TMP_Text txtJugadoresCliente;
    public TMP_Text txtPrecioLobbyCliente;
    public TMP_Text txtPremioLobbyCliente;
    public TMP_Text txtListaNombresCliente;
    public Button btnLeaveCliente;
    public GameObject pToolBar;
    public Button bBack;
    public Button bCreate;
    public Button bJoin;

    private int feeSalaActual = 0;
    private int premioSalaActual = 0;
    private bool procesandoPeticionRed = false;
    private float tiempoEsperaArranque = 5f; // Los 5 segundos de cortesía

    private void Start()
    {
        btnSearch.gameObject.SetActive(true);
        btnJoin.gameObject.SetActive(false);
        if (panelInfoPartida != null) panelInfoPartida.SetActive(false);

        btnSearch.onClick.AddListener(OnSearchClicked);
        btnJoin.onClick.AddListener(OnJoinConfirmed);

        btnLeaveHost.onClick.AddListener(AbandonarLobby);
        btnLeaveCliente.onClick.AddListener(AbandonarLobby);

        inputCodigoAmigo.onValueChanged.AddListener((texto) =>
        {
            if (btnJoin.gameObject.activeSelf)
            {
                ResetearBuscadorSinBorrarTexto();
            }
        });

        btnStartHost.onClick.AddListener(() =>
        {
            if (NetworkManager.Singleton.SceneManager == null)
            {
                Debug.LogError("Error: El SceneManager sigue siendo NULL.");
                return;
            }

            if (NetworkManager.Singleton.IsServer)
            {
                if (CardDatabase.deck != null) CardDatabase.deck.Clear();
                NetworkManager.Singleton.SceneManager.LoadScene("MainGame", UnityEngine.SceneManagement.LoadSceneMode.Single);
            }
        });
        
        if (btnLeaveMatchmaking != null) btnLeaveMatchmaking.onClick.AddListener(AbandonarLobby);
    }

    private void OnEnable()
    {
        // Suscripción temprana al evento de conexión física de Netcode
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnClientConnectedCallback += EvaluacionCondicionTransicion;
        }
    }

    private void OnDisable()
    {
        // Limpieza de eventos para no dejar basura en memoria
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnClientConnectedCallback -= EvaluacionCondicionTransicion;
        }
    }

    // El Callback Oficial del Host para cambiar de escena
    private void EvaluacionCondicionTransicion(ulong clientId)
    {
        // Solo el Host tiene autoridad para transicionar la escena
        if (!NetworkManager.Singleton.IsHost) return;

        if (SessionNetworkManager.Instance != null && SessionNetworkManager.Instance.currentSession != null)
        {
            var session = SessionNetworkManager.Instance.currentSession;
            
            // Verificamos que estamos en Matchmaking público
            if (!session.IsPrivate)
            {
                int conexionesFisicas = NetworkManager.Singleton.ConnectedClientsList.Count;
                Debug.Log($"[MATCHMAKING] Nodo {clientId} validado en red. Ocupación física: {conexionesFisicas}/{session.MaxPlayers}");

                // Si se llena físicamente la sala, mandamos a todos al juego
                if (conexionesFisicas == session.MaxPlayers)
                {
                    Debug.Log("[MATCHMAKING] ¡Cuórum topológico absoluto alcanzado! Viajando a MainGame...");
                    if (CardDatabase.deck != null) CardDatabase.deck.Clear();
                    
                    NetworkManager.Singleton.SceneManager.LoadScene("MainGame", UnityEngine.SceneManagement.LoadSceneMode.Single);
                }
            }
        }
    }

    // Método auxiliar para el listener
    private void ResetearBuscadorSinBorrarTexto()
    {
        btnSearch.gameObject.SetActive(true);
        btnSearch.interactable = true;
        btnJoin.gameObject.SetActive(false);
        if (panelInfoPartida != null) panelInfoPartida.SetActive(false);
    }

  private void Update()
    {
        if (SessionNetworkManager.Instance == null || SessionNetworkManager.Instance.currentSession == null) return;
        if (MenuManager.Instance == null) return;
        var session = SessionNetworkManager.Instance.currentSession;
        int conectadosNube = session.Players.Count;
        int maxJugadores = session.MaxPlayers;
        int premioActual = CalcularPremioDinamico(conectadosNube, maxJugadores); // O tu cálculo actual
        string textoPremio = $"{premioActual} $";

        // Mostramos el premio en todos los paneles
        if (txtPremioLobbyHost != null) txtPremioLobbyHost.text = textoPremio;
        if (txtPremioLobbyMatchmaking != null) txtPremioLobbyMatchmaking.text = textoPremio;
        if (txtPremioLobbyCliente != null) txtPremioLobbyCliente.text = textoPremio;
        
        // IMPORTANTE: El cliente también lo ve actualizado
        if (txtDetallePrize != null) txtDetallePrize.text = textoPremio;
        
        // 1. Actualización visual de contadores (X/4) en todos los paneles
        // Si es privada muestra "2/4" (esperando amigos). Si es pública muestra "2/2" (puerta cerrada).
string textoContador = session.IsPrivate ? $"{conectadosNube}/{maxJugadores}" : $"{conectadosNube}/{conectadosNube}";
        if (txtJugadoresHost != null) txtJugadoresHost.text = textoContador;
        if (txtJugadoresCliente != null) txtJugadoresCliente.text = textoContador;
        if (txtJugadoresMatchmaking != null) txtJugadoresMatchmaking.text = textoContador;

        // 2. Generación de la lista de nombres base
        string listaGenerada = "";
        for (int i = 0; i < conectadosNube; i++)
        {
            if (i == 0) listaGenerada += session.IsHost ? "TÚ (Host)\n" : "HOST\n";
            else listaGenerada += $"JUGADOR {i}\n";
        }

        // --- LÓGICA DE AUTOSTART Y CUENTA ATRÁS (SOLO PÚBLICAS) ---
        if (!session.IsPrivate)
        {
            // Restamos tiempo en cada frame
            tiempoEsperaArranque -= Time.deltaTime;

            // Añadimos la cuenta atrás visualmente a la lista de jugadores
            if (tiempoEsperaArranque > 0)
            {
                listaGenerada += $"\n<color=yellow>¡Partida encontrada!\nIniciando en {Mathf.CeilToInt(tiempoEsperaArranque)}...</color>";
            }
            else
            {
                listaGenerada += "\n<color=green>¡Conectando...</color>";
            }

            // 3. ASIGNACIÓN A TODAS LAS LISTAS (Con el contador incluido)
            if (txtListaNombresMatchmaking != null) txtListaNombresMatchmaking.text = listaGenerada;
            if (txtListaNombresHost != null) txtListaNombresHost.text = listaGenerada;
            if (txtListaNombresCliente != null) txtListaNombresCliente.text = listaGenerada;

            // 4. AutoStart (Solo el Host ejecuta la carga de escena)
            if (session.IsHost && NetworkManager.Singleton.IsServer)
            {
                int conectadosRed = NetworkManager.Singleton.ConnectedClientsList.Count;

                if (Time.frameCount % 120 == 0) 
                {
                    Debug.Log($"[DIAGNÓSTICO] Nube: {conectadosNube}/{maxJugadores} | Red NGO: {conectadosRed}/{maxJugadores}");
                }

                // SI EL CONTADOR LLEGA A CERO, LANZAMOS LA PARTIDA
                if (tiempoEsperaArranque <= 0)
                {
                    GameConfig.nPlayers = conectadosNube;
                    if (CardDatabase.deck != null) CardDatabase.deck.Clear();
                    
                    if (NetworkManager.Singleton.SceneManager != null)
                    {   
                        
                        Debug.Log("Lanzando partida pública...");
                        NetworkManager.Singleton.SceneManager.LoadScene("MainGame", UnityEngine.SceneManagement.LoadSceneMode.Single);
                        this.enabled = false; 
                    }
                }
            }
        }
        else
        {
            // (Para partidas privadas, mantenemos la lógica normal sin cuenta atrás)
            if (txtListaNombresMatchmaking != null) txtListaNombresMatchmaking.text = listaGenerada;
            if (txtListaNombresHost != null) txtListaNombresHost.text = listaGenerada;
            if (txtListaNombresCliente != null) txtListaNombresCliente.text = listaGenerada;
        }
    }

    // =======================================================
    // 1. EL HOST CREA LA SALA
    // =======================================================
    public async void CrearSalaPrivadaDesdeUI()
    {
        // 1. CANDADO LÓGICO: Si ya está creando una, ignoramos más clics
        if (procesandoPeticionRed) return; 
        // 2. EXTRAER COSTES Y VALIDAR ECONOMÍA ANTES DE NADA
        int entryFee = int.Parse(MenuManager.Instance.privateEntryFee.opciones[MenuManager.Instance.privateEntryFee.ObtenerIndice()]);

        if (TopBarUI.Instance != null && !TopBarUI.Instance.TieneSuficientes(entryFee))
        {
            Debug.LogWarning("<color=red>FONDOS INSUFICIENTES:</color> No puedes crear esta sala.");
            
            // Opcional: Podrías hacer que el texto del coste parpadee en rojo aquí
            if (txtPrecioLobbyHost != null) txtPrecioLobbyHost.text = "<color=red>SIN DINERO</color>";
            
            return; // CORTAMOS EL CÓDIGO AQUÍ. No hay dinero, no hay sala.
        }
        procesandoPeticionRed = true;

        // 2. CANDADO VISUAL: Desactivamos el botón de crear
        if (bCreate != null) bCreate.interactable = false;
        if (btnStartHost != null) btnStartHost.interactable = false;
        
        Debug.Log("Lanzando petición de partida Privada a la nube...");
        
        pToolBar.SetActive(false);
        bBack.gameObject.SetActive(false);

        int maxJugadores = MenuManager.Instance.privatePlayers.ObtenerIndice() + 2;
        //int entryFee = int.Parse(MenuManager.Instance.privateEntryFee.opciones[MenuManager.Instance.privateEntryFee.ObtenerIndice()]);
        int prizeTotal = MenuManager.Instance.ObtenerPremioPrivadaCalculado();

        int difficulty = MenuManager.Instance.privateDifficulty.ObtenerIndice();

        string tiempoStr = MenuManager.Instance.privateTime.opciones[MenuManager.Instance.privateTime.ObtenerIndice()].Replace("s", "");
        int turnTime = int.Parse(tiempoStr);

        GameConfig.difficulty = difficulty;
        GameConfig.nPlayers = maxJugadores;

        // Llamada pesada a la nube
        string codigo = await SessionNetworkManager.Instance.CrearSalaPrivada(maxJugadores, entryFee, prizeTotal, difficulty, turnTime);

        if (!string.IsNullOrEmpty(codigo))
        {
            if (txtCodigoGeneradoHost != null) txtCodigoGeneradoHost.text = $"CODE: {codigo}";

            if (txtPrecioLobbyHost != null) txtPrecioLobbyHost.text = $"{entryFee}";
            if (txtPremioLobbyHost != null) txtPremioLobbyHost.text = $"{prizeTotal}";

            MenuManager.Instance.MostrarPrivateLobby();

            if (btnStartHost != null) btnStartHost.interactable = true;
        }
        else
        {
            Debug.LogError("Error en la UI: Falló la creación de la sala.");
            pToolBar.SetActive(true); 
            bBack.gameObject.SetActive(true);
        }

        // 3. LIBERAR CANDADOS
        if (bCreate != null) bCreate.interactable = true;
        procesandoPeticionRed = false;
    }
    // =======================================================
    // 2. CLIENTE FASE BÚSQUEDA (Botón Search)
    // =======================================================
    private async void OnSearchClicked()
    {
        string codigo = inputCodigoAmigo.text.Trim().ToUpper();
        if (string.IsNullOrEmpty(codigo)) return;

        btnSearch.interactable = false;
        if (txtDetalleFee != null) txtDetalleFee.text = "Buscando...";

        var (feeEncontrado, premioEncontrado) = await SessionNetworkManager.Instance.PrevisualizarSalaExterna(codigo);

        if (feeEncontrado >= 0)
        {
            feeSalaActual = feeEncontrado;
            premioSalaActual = premioEncontrado;
            var session = SessionNetworkManager.Instance.currentSession;

            if (panelInfoPartida != null) panelInfoPartida.SetActive(true);

            // if (txtDetalleJugadores != null) txtDetalleJugadores.text = $"Jugadores: {session.Players.Count}/{session.MaxPlayers}";
            if (txtDetalleFee != null) txtDetalleFee.text = $"{feeSalaActual}";
            if (txtDetallePrize != null) txtDetallePrize.text = $"{premioSalaActual}"; // Pintamos el premio extraído de la nube

            if (TopBarUI.Instance.TieneSuficientes(feeSalaActual))
            {
                btnSearch.gameObject.SetActive(false);
                btnJoin.gameObject.SetActive(true);
                btnJoin.interactable = true;
            }
            else
            {
                if (txtDetalleFee != null) txtDetalleFee.text = "<color=red>¡DINERO INSUFICIENTE!</color>";
                btnSearch.interactable = true;
                SessionNetworkManager.Instance.AbandonarSala();
            }
        }
        else
        {
            btnSearch.interactable = true;
            if (panelInfoPartida != null) panelInfoPartida.SetActive(false);
            inputCodigoAmigo.text = "ERROR";
        }
    }


    // =======================================================
    // 3. CLIENTE FASE UNIÓN (Botón Join)
    // =======================================================
    private async void OnJoinConfirmed()
    {
        btnJoin.interactable = false;
        bBack.gameObject.SetActive(false);

        
        string codigo = inputCodigoAmigo.text.Trim().ToUpper();

        
        bool exito = await SessionNetworkManager.Instance.RealizarUnionDefinitiva(codigo);

        if (exito)
        {
            MenuManager.Instance.MostrarClientLobby();

            if (txtPrecioLobbyCliente != null) txtPrecioLobbyCliente.text = $"{feeSalaActual}";
            if (txtPremioLobbyCliente != null) txtPremioLobbyCliente.text = $"{premioSalaActual}";

            ResetearBuscador();
        }
        else
        {
            btnJoin.interactable = true;
            bBack.gameObject.SetActive(true);
            Debug.LogError("Error al intentar unirse definitivamente a la sala.");
        }
    }
    public int CalcularPremioDinamico(int conectados, int maximo)
{
    // 1. Obtenemos el Fee (Cuota) que configuró el Host
    // Asumimos que lo tienes guardado en GameConfig o lo leemos del selector
    string textoFee = MenuManager.Instance.privateEntryFee.opciones[MenuManager.Instance.privateEntryFee.ObtenerIndice()];
    int entryFee = int.Parse(textoFee);

    // 2. Cálculo base: Jugadores que han pagado la entrada
    int premioBase = conectados * entryFee;

    // 3. Cálculo de Bots: Cuántos huecos quedan
    int numBots = maximo - conectados;
    
    // 4. Bonus por dificultad (solo si hay bots)
    // Si la dificultad es "Alta" (índice 2), el bonus es mayor
    int bonusDificultadIA = MenuManager.Instance.privateDifficulty.ObtenerIndice() * 25; 
    int premioBots = numBots * bonusDificultadIA;

    return premioBase + premioBots;
}
    // =======================================================
    // 4. LIMPIEZA Y ABANDONO
    // =======================================================
    public void AbandonarLobby()
    {
        SessionNetworkManager.Instance.AbandonarSala();
        MenuManager.Instance.MostrarHub();
        ResetearBuscador();
        pToolBar.SetActive(true);
        bBack.gameObject.SetActive(true);

        if (txtListaNombresHost != null) txtListaNombresHost.text = "";
        if (txtListaNombresCliente != null) txtListaNombresCliente.text = "";
    }

    public void ResetearBuscador()
    {
        btnSearch.gameObject.SetActive(true);
        btnSearch.interactable = true;
        btnJoin.gameObject.SetActive(false);
        if (panelInfoPartida != null) panelInfoPartida.SetActive(false);
        inputCodigoAmigo.text = "";
    }

    public void ResetearLobbyCompleto()
    {
        ResetearBuscador();

        if (bBack != null) bBack.gameObject.SetActive(true);
        if (txtListaNombresHost != null) txtListaNombresHost.text = "";
        if (txtListaNombresCliente != null) txtListaNombresCliente.text = "";

        if (MenuManager.Instance != null)
        {
            if (MenuManager.Instance.privatePlayers != null) MenuManager.Instance.privatePlayers.ResetearComponente();
            if (MenuManager.Instance.privateEntryFee != null) MenuManager.Instance.privateEntryFee.ResetearComponente();
            if (MenuManager.Instance.privateDifficulty != null) MenuManager.Instance.privateDifficulty.ResetearComponente();
            if (MenuManager.Instance.privateTime != null) MenuManager.Instance.privateTime.ResetearComponente();

            MenuManager.Instance.CalcularPremioPrivada();
        }
    }
}