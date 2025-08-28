using Photon.Pun;
using UnityEngine;
using Sirenix.OdinInspector;
using AEB.Utilities;
using System;
using ExitGames.Client.Photon;
using System.Collections.Generic;
using Photon.Realtime;
using System.Linq;
using BNG;

namespace AEB.Photon
{
    /// <summary>
    /// Manages networked objects, providing caching and retrieval functionality
    /// for GameObjects and INetworked components. Handles events related to object
    /// instantiation and maintains mappings between player IDs, view IDs, and their
    /// corresponding GameObjects.
    /// </summary>
    public class NetworkedObjectsManager : Singleton<NetworkedObjectsManager>
    {
        #region Fields

        /// <summary>
        /// Maps player IDs to their corresponding GameObjects.
        /// </summary>
        [BoxGroup(GROUP_PLAYER), SerializeField, ListDrawerSettings(DefaultExpandedState = true), ReadOnly, HideLabel]
        protected ListDictionary<int, GameObject> playerIdToObjectMap = new();

        /// <summary>
        /// Maps view IDs to their corresponding GameObjects.
        /// </summary>
        [BoxGroup(GROUP_OBJECTS), SerializeField, ListDrawerSettings(DefaultExpandedState = true), ReadOnly, HideLabel]
        protected ListDictionary<int, GameObject> viewIdToObjectMap = new();

        /// <summary>
        /// Caches GameObjects and their associated INetworked components.
        /// </summary>
        protected ListDictionary<GameObject, INetworked> iNetworkedCache = new();

        /// <summary>
        /// The identifier for player objects.
        /// </summary>
        const string PLAYER_IDENTIFIER = "Player";

        /// <summary>
        /// The group label for player objects in the inspector.
        /// </summary>
        const string GROUP_PLAYER = "Players";

        /// <summary>
        /// The group label for other objects in the inspector.
        /// </summary>
        const string GROUP_OBJECTS = "Objects";

        GameObject _offlineLocalPlayer;

        #endregion

        #region Properties
		
		/// <summary>
        /// Gets the GameObject of the local player instance.
        /// </summary>
        public GameObject LocalPlayerInstance
        {
            get
            {
                if (PhotonNetwork.InRoom)
                {
                    var tagObject = PhotonNetwork.LocalPlayer.TagObject;
                    if (tagObject == null)
                        return null;
                    return tagObject as GameObject;
                }
                else
                    return _offlineLocalPlayer ??= FindFirstObjectByType<BNGPlayerController>()?.gameObject;
            }
        }

        /// <summary>
        /// Gets the GameObject of the second player in the room (if any).
        /// </summary>
        public GameObject SecondPlayerInstance
        {
            get
            {
                if (PhotonNetwork.InRoom)
                {
                    GameObject tagObject = PhotonNetwork.LocalPlayer.TagObject as GameObject;
                    if (tagObject == null)
                        return null;

                    foreach (var gameObject in playerIdToObjectMap.Values)
                        if (gameObject != tagObject) return gameObject;

                    return null;
                }
                else
                    return null;
            }
        }

        /// <summary>
        /// Gets the GameObject of the master client player in the room.
        /// </summary>
        public GameObject MasterPlayerInstance
        {
            get
            {
                if (PhotonNetwork.InRoom)
                {
                    GameObject tagObject = PhotonNetwork.LocalPlayer.TagObject as GameObject;
                    if (tagObject == null) return null;


                    PhotonView view = tagObject.GetComponent<PhotonView>();
                    if (view == null) return null;

                    if (view.Owner.IsMasterClient)
                        return tagObject;

                    foreach (var gameObject in playerIdToObjectMap.Values)
                        if (gameObject != tagObject) return gameObject;

                    return null;
                }
                else
                    return null;
            }
        }

        /// <summary>
        /// Gets the GameObject of the client player instance.
        /// </summary>
        public GameObject ClientPlayerInstance
        {
            get
            {
                if (LocalPlayerInstance == MasterPlayerInstance) 
                        return SecondPlayerInstance;
                else    return LocalPlayerInstance;
            }
        }
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs when any GameObject is instantiated on the network.
        /// </summary>
        public event Action OnAnyObjectInstantiation;

        /// <summary>
        /// Occurs when any GameObject is instantiated on the network and provides the instantiated GameObject.
        /// </summary>
        public event Action<GameObject> OnObjectInstantiation;

        /// <summary>
        /// Occurs when any Player GameObject is instantiated on the network.
        /// </summary>
        public event Action OnAnyPlayerInstantiation;

        /// <summary>
        /// Occurs when local Player GameObject is instantiated on the network.
        /// </summary>
        public event Action OnLocalPlayerInstantiation;

        /// <summary>
        /// Occurs when any Player GameObject is instantiated on the network and provides the instantiated Player GameObject.
        /// </summary>
        public event Action<GameObject> OnPlayerInstantiation;

        /// <summary>
        /// Occurs when remote Player GameObject is instantiated on the network.
        /// </summary>
        public event Action<GameObject> OnRemotePlayerInstantiationGameObject;

        /// <summary>
        /// Occurs when remote Player GameObject is instantiated on the network.
        /// </summary>
        public event Action OnRemotePlayerInstantiation;
		
        #endregion

        #region Protected

        protected override void Awake()
        {
            ClearINetworkedCache();
            UpdateINetworkedCache(viewIdToObjectMap.Values.ToList());

            base.Awake();
        }

        protected override void Initialize()
        {
            base.Initialize();

            PhotonNetwork.NetworkingClient.EventReceived += OnEvent;
        }

        protected override void Terminate()
        {
            if (instance.GetInstanceID() != GetInstanceID())
            {
                instance.playerIdToObjectMap = playerIdToObjectMap;
                instance.viewIdToObjectMap = viewIdToObjectMap;
                instance.iNetworkedCache = iNetworkedCache;
            }
            base.Terminate();

            PhotonNetwork.NetworkingClient.EventReceived -= OnEvent;
        }

        #endregion

        #region Public

        /// <summary>
        /// Caches a PhotonView by raising a network event with its ViewID.
        /// </summary>
        /// <param name="photonView">The PhotonView to cache.</param>
        public void CacheMe(PhotonView photonView)
        {
            if (photonView == null) return;

            RaiseEventOptions raiseEventOptions = new RaiseEventOptions { Receivers = ReceiverGroup.All };
            PhotonNetwork.RaiseEvent(PhotonEvents.OBJECT_INSTANTIATION, photonView.ViewID, raiseEventOptions, SendOptions.SendReliable);
        }

        /// <summary>
        /// Caches a GameObject by caching its associated PhotonView.
        /// </summary>
        /// <param name="gameObject">The GameObject to cache.</param>
        public void CacheMe(GameObject gameObject)
        {
            PhotonView photonView = gameObject.GetComponent<PhotonView>();
            if (photonView != null)
            {
                CacheMe(photonView);
                return;
            }
            else
            {
                if (gameObject.TryGetComponent<INetworked>(out var iNetworked))
                    if (!iNetworkedCache.Contains(gameObject))
                        iNetworkedCache.Add(gameObject, iNetworked);
            }
        }

        /// <summary>
        /// Retrieves the view ID of a GameObject.
        /// </summary>
        /// <param name="gameObject">The GameObject whose PhotonView ID is being retrieved.</param>
        /// <returns>The PhotonView ID, or -1 if none exists.</returns>
        public int GetViewID(GameObject gameObject)
        {
            if (playerIdToObjectMap.TryGet(gameObject, out int viewID))
                return viewID;
            if (viewIdToObjectMap.TryGet(gameObject, out viewID))
                return viewID;
            return -1;
        }

        /// <summary>
        /// Tries to retrieve the view ID of a GameObject.
        /// </summary>
        /// <param name="gameObject">The GameObject whose PhotonView ID is being retrieved.</param>
        /// <param name="viewID">When this method returns, contains the PhotonView ID if one exists, or -1 if none exists.</param>
        /// <returns>true if the view ID was successfully retrieved; otherwise, false.</returns>
        public bool TryGetViewID(GameObject gameObject, out int viewID)
        {
            if (playerIdToObjectMap.TryGet(gameObject, out viewID))
                return true;
            if (viewIdToObjectMap.TryGet(gameObject, out viewID))
                return true;
            viewID = -1;
            return false;
        }

        /// <summary>
        /// Retrieves a GameObject by its PhotonView ID.
        /// </summary>
        /// <param name="viewID">The PhotonView ID of the GameObject.</param>
        /// <returns>The GameObject if found, null otherwise.</returns>
        public GameObject GetObject(int viewID)
        {
            return viewIdToObjectMap.Get(viewID);
        }

        /// <summary>
        /// Retrieves a GameObject by its PhotonView.
        /// </summary>
        /// <param name="viewID">The PhotonView of the GameObject.</param>
        /// <returns>The GameObject if found, null otherwise.</returns>
        public GameObject GetObject(PhotonView view)
        {
            return viewIdToObjectMap.Get(view.ViewID);
        }

        /// <summary>
        /// Retrieves a Player GameObject by its PhotonView ID.
        /// </summary>
        /// <param name="viewID">The PhotonView ID of the Player.</param>
        /// <returns>The GameObject if found, null otherwise.</returns>
        public GameObject GetPlayer(int viewID)
        {
            return playerIdToObjectMap.Get(viewID);
        }

        /// <summary>
        /// Retrieves a Player GameObject by its PhotonView.
        /// </summary>
        /// <param name="viewID">The PhotonView of the Player.</param>
        /// <returns>The GameObject if found, null otherwise.</returns>
        public GameObject GetPlayer(PhotonView view)
        {
            return playerIdToObjectMap.Get(view.ViewID);
        }

        /// <summary>
        /// Returns an array of all player GameObjects.
        /// </summary>
        /// <returns>An array of GameObjects representing all players.</returns>
        public GameObject[] GetAllPlayers()
        {
            return playerIdToObjectMap.Values.ToArray();
        }

        public GameObject[] GetAllObjects()
        {
            return viewIdToObjectMap.Values.ToArray();
        }

        /// <summary>
        /// Retrieves the INetworked component associated with the specified GameObject.
        /// </summary>
        /// <param name="gameObject">The GameObject to retrieve the INetworked component from.</param>
        /// <returns>The INetworked component if found, otherwise null.</returns>
        public INetworked GetNetworked(GameObject gameObject)
        {
            if (iNetworkedCache.TryGet(gameObject, out var networked))
                return networked;

            return null;
        }

        /// <summary>
        /// Retrieves the GameObject associated with the specified INetworked component.
        /// </summary>
        /// <param name="iNetworked">The INetworked component to retrieve the GameObject from.</param>
        /// <returns>The GameObject if found, otherwise null.</returns>
        public GameObject GetObject(INetworked iNetworked)
        {
            if (iNetworkedCache.TryGet(iNetworked, out var gameObject))
                return gameObject;

            return null;
        }

        /// <summary>
        /// Attempts to retrieve the INetworked component associated with the specified GameObject.
        /// </summary>
        /// <param name="gameObject">The GameObject to retrieve the INetworked component from.</param>
        /// <param name="iNetworked">The output parameter to store the retrieved INetworked component.</param>
        /// <returns>True if the INetworked component is found, otherwise false.</returns>
        public bool TryGetINetworked(GameObject gameObject, out INetworked iNetworked)
        {
            if (gameObject == null) { iNetworked = null; return false; }

            if (iNetworkedCache.TryGet(gameObject, out iNetworked))
                return true;

            return false;
        }

        /// <summary>
        /// Attempts to retrieve the GameObject associated with the specified INetworked component.
        /// </summary>
        /// <param name="iNetworked">The INetworked component to retrieve the GameObject from.</param>
        /// <param name="gameObject">The output parameter to store the retrieved GameObject.</param>
        /// <returns>True if the GameObject is found, otherwise false.</returns>
        public bool TryGetIGameObject(INetworked iNetworked, out GameObject gameObject)
        {
            if (iNetworked == null) { gameObject = null; return false; }

            if (iNetworkedCache.TryGet(iNetworked, out gameObject))
                return true;

            return false;
        }

        /// <summary>
        /// Updates the INetworked cache based on the provided list of GameObjects.
        /// </summary>
        /// <param name="gameObjects">List of GameObjects to update the cache with.</param>
        public void UpdateINetworkedCache(List<GameObject> gameObjects)
        {
            foreach (var item in gameObjects)
                if (item != null)
                    if (item.TryGetComponent<INetworked>(out var iNetworked))
                        if (!iNetworkedCache.Contains(item))
                            iNetworkedCache.Add(item, iNetworked);
        }

        /// <summary>
        /// Clears the INetworked cache.
        /// </summary>
        public void ClearINetworkedCache()
        {
            iNetworkedCache.Clear();
        }

        #endregion

        #region CallBacks

        /* NOTE: Caching these objects like this may not the best solution. 
        The OnPhotonInstantiate does not work as expected, and considering that object instantiation generally does not occur very frequently, 
        the solution was implemented in this manner. If you have better ideas for optimization, feel free to apply them.
        */
        void OnEvent(EventData photonEvent)
        {
            if (photonEvent.Code != PhotonEvents.OBJECT_INSTANTIATION) return;

            PhotonView photonView = PhotonNetwork.GetPhotonView((int)photonEvent.CustomData);

            if (photonView == null) return;

            if (photonView.gameObject.tag == PLAYER_IDENTIFIER && photonView.gameObject.layer == LayerMask.NameToLayer(PLAYER_IDENTIFIER))
            {
                if (!playerIdToObjectMap.Contains(photonView.ViewID))
                    playerIdToObjectMap.Add(photonView.ViewID, photonView.gameObject);
                if (photonView.Owner == PhotonNetwork.LocalPlayer)
                    OnLocalPlayerInstantiation?.Invoke();
                else
                {
                    OnRemotePlayerInstantiationGameObject?.Invoke(photonView.gameObject);
                    OnRemotePlayerInstantiation?.Invoke();
                }

                OnPlayerInstantiation?.Invoke(photonView.gameObject);
                OnAnyObjectInstantiation?.Invoke();
            }
            else
            {
                if (!viewIdToObjectMap.Contains(photonView.ViewID))
                    viewIdToObjectMap.Add(photonView.ViewID, photonView.gameObject);
                UpdateINetworkedCache(new List<GameObject>() { photonView.gameObject });
                OnObjectInstantiation?.Invoke(photonView.gameObject);
                OnAnyObjectInstantiation?.Invoke();
            }
        }

        #endregion

        #region GUI
#if UNITY_EDITOR
        const string GROUP_BUTTONS = "Buttons";
        const string BUTTON_COLLECT = "Collect Existing Network Objects";
        const string BUTTON_RESET = "Reset";

        [HorizontalGroup(GROUP_BUTTONS, 0.2f)]
        [Button(BUTTON_RESET)]
        public void ResetList()
        {
            viewIdToObjectMap.Clear();
            Debug.Log("List has been reseted successfully.");
        }

        [HorizontalGroup(GROUP_BUTTONS, 0.8f)]
        [Button(BUTTON_COLLECT)]
        public void CollectExistingPhotonViews()
        {
            viewIdToObjectMap.Clear();
            PhotonView[] views = FindObjectsOfType<PhotonView>(true);
            foreach (var view in views)
            {
                if (viewIdToObjectMap.Get(view.ViewID) == null)
                {
                    viewIdToObjectMap.Add(view.sceneViewId, view.gameObject);
                    Debug.Log($"{view.sceneViewId}-({view.gameObject.name}) object has been added.");
                }
            }
        }
#endif
        #endregion
    }
}