using BNG;
using Photon.Pun;
using Photon.Realtime;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using SOLA.Photon;
using System.Linq;
using System.Collections;
using System;

#if UNITY_EDITOR
using SOLA.Character;
using UnityEditor;
#endif

namespace SOLA.Character
{
    public class NetworkGrabber : MonoBehaviourPunCallbacks, IPunOwnershipCallbacks
    {
        #region Fields

        // General
        /// <summary>
        /// Flag to process grabbable objects.
        /// </summary>
        public bool ProcessGrabbables = false;

        /// <summary>
        /// Flag to process INetworked objects.
        /// </summary>
        public bool ProcessINetworkeds = true;

        // Grabbables
        /// <summary>
        /// List of currently detected grabbable colliders.
        /// </summary>
        protected List<Collider> grabbables = new();

        /// <summary>
        /// List of grabbers associated with this object.
        /// </summary>
        [HideInInspector]
        public List<Grabber> Grabbers = new List<Grabber>();

        /// <summary>
        /// Array of GrabbablesInTrigger components.
        /// </summary>
        protected GrabbablesInTrigger[] _gits;

        /// <summary>
        /// Array of INetworkedsInTrigger components.
        /// </summary>
        protected INetworkedsInTrigger[] _inits;

        // Actions
        /// <summary>
        /// Dictionary to store actions for grabbers.
        /// </summary>
        protected Dictionary<Grabber, (UnityAction<Grabbable> grabAction, UnityAction<Grabbable> releaseAction)> _grabberActions = new();

        // Requests
        /// <summary>
        /// Time of the last ownership request.
        /// </summary>
        protected double lastRequestTime;

        /// <summary>
        /// Interval between ownership requests.
        /// </summary>
        protected float requestInterval = 0.1f;

        /// <summary>
        /// Timeout duration for ownership requests.
        /// </summary>
        protected const float requestTimeout = 3f;

        /// <summary>
        /// Interval for checking ownership requests.
        /// </summary>
        protected const float requestCheckInterval = 0.1f;

        /// <summary>
        /// Dictionary to track currently requesting ownership objects.
        /// </summary>
        protected Dictionary<INetworked, double> _currentlyRequestingOwnership = new();

        // Demands
        /// <summary>
        /// Time to reset the demand state.
        /// </summary>
        protected float demandResetTime = 1.5f;

        /// <summary>
        /// Dictionary to store demand reset coroutines.
        /// </summary>
        protected Dictionary<int, Coroutine> _demandResetCoroutines = new();

        #endregion

        #region Events

        /// <summary>
        /// Event triggered when there is a demand related to the GameObject.
        /// </summary>
        public event Action<GameObject, bool> OnDemand;

        #endregion

        #region Unity

        protected virtual void Start()
        {
            _gits = new GrabbablesInTrigger[Grabbers.Count];
            _inits = new INetworkedsInTrigger[Grabbers.Count];

            for (int i = 0; i < Grabbers.Count; i++) { 
                _gits[i] = Grabbers[i].GetComponent<GrabbablesInTrigger>();
                _inits[i] = Grabbers[i].GetComponent<INetworkedsInTrigger>();
            }  
        }

        protected virtual void Update()
        {
            if (!photonView.IsMine || !PhotonNetwork.IsConnected || !PhotonNetwork.InRoom) return;

            CheckGrabbablesTransfer();
        }

        public override void OnEnable()
        {
            base.OnEnable();

            if (!photonView.IsMine || !PhotonNetwork.IsConnected || !PhotonNetwork.InRoom) return;

            foreach (Grabber grabber in Grabbers)
            {
                UnityAction<Grabbable> actionGrab = (grabbable) => HandleOnGrabEvent(grabber, grabbable);
                UnityAction<Grabbable> actionRelease = (grabbable) => HandleOnReleaseEvent(grabber, grabbable);

                grabber.onGrabEvent.AddListener(actionGrab);
                grabber.onReleaseEvent.AddListener(actionRelease);

                _grabberActions[grabber] = (actionGrab, actionRelease);
            }
        }

        public override void OnDisable()
        {
            base.OnDisable();

            if (!photonView.IsMine || !PhotonNetwork.IsConnected || !PhotonNetwork.InRoom) return;

            foreach (var entry in _grabberActions)
            {
                entry.Key.onGrabEvent.RemoveListener(entry.Value.grabAction);
                entry.Key.onReleaseEvent.RemoveListener(entry.Value.releaseAction);
            }

            _grabberActions.Clear();

            StopAllCoroutines();
        }

        #endregion

        #region Private

        void CheckGrabbablesTransfer()
        {
            if (PhotonNetwork.Time - lastRequestTime < requestInterval) return;

            List<Collider> newGrabbables = new();

            if (ProcessGrabbables)
                foreach (GrabbablesInTrigger git in _gits)
                {
                    AddUniqueGrabbables(newGrabbables, git.NearbyGrabbables.Keys); // In Hand
                    AddUniqueGrabbables(newGrabbables, git.ValidRemoteGrabbables.Keys); // Remote Grabbables
                }

            if (ProcessINetworkeds)
                foreach (INetworkedsInTrigger init in _inits)
                {
                    AddUniqueGrabbables(newGrabbables, init.NearbyINetworkeds.Keys); // In Hand
                    AddUniqueGrabbables(newGrabbables, init.ValidRemoteINetworkeds.Keys); // Remote Grabbables
                }

            var addedGrabbables = newGrabbables.Except(grabbables).ToList();
            var removedGrabbables = grabbables.Except(newGrabbables).ToList();

            grabbables = newGrabbables;

            foreach (var item in addedGrabbables)
            {
                int grabObjectId = NetworkedObjectsManager.Instance.GetViewID(item.gameObject);
                photonView.RPC(nameof(RPC_Demand), RpcTarget.AllViaServer, grabObjectId, true);
            }

            foreach (var item in removedGrabbables)
            {
                int grabObjectId = NetworkedObjectsManager.Instance.GetViewID(item.gameObject);
                photonView.RPC(nameof(RPC_Demand), RpcTarget.AllViaServer, grabObjectId, false);
            }

            RequestOwnerShipForGrabbables(newGrabbables);
            lastRequestTime = PhotonNetwork.Time;
        }

        void AddUniqueGrabbables(List<Collider> grabbables, IEnumerable<Collider> newGrabbables)
        {
            foreach (var grabbable in newGrabbables)
                if (!grabbables.Contains(grabbable))
                    grabbables.Add(grabbable);
        }

        void RequestOwnerShipForGrabbables(List<Collider> grabbables)
        {
            if (grabbables == null) return;
            foreach (var grab in grabbables) {
                if (NetworkedObjectsManager.Instance.TryGetINetworked(grab.gameObject, out var networked)) 
                    if (networked.IsOwnershipRequestable)
                        networked.RequestOwnership();
            }
        }

        void HandleOnGrabEvent(Grabber grabber, Grabbable grabbable)
        {
            int grabObjectId = NetworkedObjectsManager.Instance.GetViewID(grabbable.gameObject);
                photonView.RPC(nameof(RPC_Demand), RpcTarget.AllViaServer, grabObjectId, false);

            // NOTE: There should not be any case where GetViewID returns '-1', 
            // which indicates that the object and ID could not be found.
            // That's why TryGetViewID has been included to avoid errors.
            // If you encounter any issues later, try to understand why it fails and solve it.
            if (NetworkedObjectsManager.Instance.TryGetViewID(grabbable.gameObject, out var viewID))
                photonView.RPC(nameof(RPC_Grab), RpcTarget.Others, Grabbers.IndexOf(grabber), true, viewID);
        }

        void HandleOnReleaseEvent(Grabber grabber, Grabbable grabbable)
        {
            photonView.RPC(nameof(RPC_Grab), RpcTarget.Others, Grabbers.IndexOf(grabber), false, NetworkedObjectsManager.Instance.GetViewID(grabbable.gameObject));
        }

        void TransferOwnership(INetworked networked, Player requestingPlayer)
        {
            if (networked.Demander == requestingPlayer)
                networked.TransferOwnership(requestingPlayer.ActorNumber);

            _currentlyRequestingOwnership[networked] = default;
        }

        IEnumerator CheckWaitInvoke(Action action, Func<bool> condition, float timeout, float? checkInterval = null)
        {
            if (checkInterval.HasValue)
            {
                float startTime = Time.time;

                while (Time.time - startTime < timeout)
                {
                    if (condition())
                    {
                        action();
                        yield break;
                    }
                    yield return new WaitForSeconds(checkInterval.Value);
                }
            }
            else
            {
                yield return new WaitForSeconds(timeout);
                if (condition())
                    action();
            }
        }

        #endregion

        #region RPCs

        [PunRPC]
        void RPC_Grab(int grabberIndex, bool isGrab, int grabObjectId)
        {      
            GameObject grabObject = NetworkedObjectsManager.Instance.GetObject(grabObjectId);

            // NOTE: This should not happen normally. If it does, investigate.
            if (grabObject == null) return;

            Grabber grabber = Grabbers[grabberIndex];
            Grabbable grabbable = grabObject.GetComponent<Grabbable>();
            // OPTIMIZE: There is potential for improvement here, as every attempt to grab an item necessitates retrieving the 'Grabbable' component. Consider optimizing this process.
            if (isGrab && grabbable != null)
                grabber.GrabGrabbable(grabbable);
            else
                grabber.TryRelease();
        }

        [PunRPC]
        void RPC_Demand(int grabObjectId, bool demand)
        {
            GameObject grabObject = NetworkedObjectsManager.Instance.GetObject(grabObjectId);
            if (!NetworkedObjectsManager.Instance.TryGetINetworked(grabObject, out var networked)) return;
            bool stateChanged = false;
            if (demand)
            {
                if (networked.Demander == null)
                { networked.Demander = photonView.Owner; stateChanged = true; }
            }
            else          
            {
                if (networked.Demander == photonView.Owner)
                { networked.Demander = null; stateChanged = true; }
            }

            if (stateChanged) OnDemand?.Invoke(grabObject, demand);

            if (!photonView.IsMine) return;

            if (_demandResetCoroutines.ContainsKey(grabObjectId))
            {
                StopCoroutine(_demandResetCoroutines[grabObjectId]);
                _demandResetCoroutines.Remove(grabObjectId);
            }

            if (demand)
            {
                _demandResetCoroutines[grabObjectId] = StartCoroutine(CheckWaitInvoke(
                    () => photonView.RPC(nameof(RPC_Demand), RpcTarget.AllViaServer, grabObjectId, false),
                    () => networked.Demander == photonView.Owner,
                    demandResetTime
                ));
            }
        }

        #endregion

        #region Callbacks

        public void OnOwnershipRequest(PhotonView targetView, Player requestingPlayer)
        {
            if (targetView.Owner != null && targetView.Owner != PhotonNetwork.LocalPlayer) return;
            if (!NetworkedObjectsManager.Instance.TryGetINetworked(targetView.gameObject, out INetworked networked)) return;
            if (_currentlyRequestingOwnership.TryGetValue(networked, out var time) && Time.time - time <= requestCheckInterval) return;

            StartCoroutine(CheckWaitInvoke(
                () => TransferOwnership(networked, requestingPlayer),
                () => networked.IsOwnershipTransferable,
                requestTimeout,
                requestCheckInterval
            ));

            _currentlyRequestingOwnership[networked] = Time.time;
        }

        public void OnOwnershipTransfered(PhotonView targetView, Player requestingPlayer) { }

        public void OnOwnershipTransferFailed(PhotonView targetView, Player requestingPlayer) { }

        #endregion
    }
}

#if UNITY_EDITOR
[CustomEditor(typeof(NetworkGrabber))]
public class NetworkHandPosersEditor : Editor
{
    SerializedProperty GrabbersProp;

    void OnEnable()
    {
        GrabbersProp = serializedObject.FindProperty("Grabbers");
    }

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUI.BeginDisabledGroup(true);

        if (GrabbersProp.arraySize > 0)
        {
            Rect outerRect = EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            GUIStyle boldStyle = new GUIStyle(EditorStyles.label);
            boldStyle.fontStyle = FontStyle.Bold;
            EditorGUILayout.LabelField("Observed Grabbers", boldStyle);

            for (int i = 0; i < GrabbersProp.arraySize; i++)
            {
                SerializedProperty element = GrabbersProp.GetArrayElementAtIndex(i);

                using (new EditorGUI.DisabledScope(true))
                {
                    Rect innerRect = EditorGUILayout.BeginHorizontal();

                    EditorGUI.indentLevel++;

                    EditorGUILayout.PropertyField(element, true);

                    EditorGUI.indentLevel--;

                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.EndVertical();

            EditorGUIUtility.AddCursorRect(outerRect, MouseCursor.Arrow);
        }
        else
        {
            EditorGUILayout.HelpBox("Any Grabber is not found. Make sure there are Grabbers and press the Find button.", MessageType.Info);
        }

        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space();

        if (Application.isPlaying)
        {
            GUI.enabled = false;
        }

        if (GUILayout.Button("Find Grabbers"))
        {
            FindHandPosers();
        }

        GUI.enabled = true;
    }

    void FindHandPosers()
    {
        NetworkGrabber networkGrabber = (NetworkGrabber)target;
        networkGrabber.Grabbers = new List<Grabber>(networkGrabber.GetComponentsInChildren<Grabber>());
        GrabbersProp.serializedObject.Update();
    }
}
#endif