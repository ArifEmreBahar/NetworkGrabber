#if PUN_2_OR_NEWER
using Photon.Pun;
using Photon.Realtime;
using SOLA.Photon;
using SOLA.Photon.Utility;
#endif
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace BNG
{
#if PUN_2_OR_NEWER
    /// <summary>
    /// A networked grabbable object that synchronizes its state across the network using Photon PUN2.
    /// </summary>
    public class NetworkedGrabbable : Grabbable, IMovableNetworked, IPunOwnershipCallbacks
    {
        #region Fields

        /// <summary>
        /// NetworkTransform component used for synchronizing the object's transform across the network.
        /// </summary>
        protected NetworkTransform networkTransform;

        /// <summary>
        /// Indicates whether the object is currently requesting ownership transfer.
        /// </summary>
        protected bool requestingOwnership;

        Grabber _lastRemoteGrabber;
        bool _syncRemoteGrabbing;
        float _remoteFlyTimer;
        public float minRemoteFlyTime = 0.75f;
        public float endRemoteFlyDelay = 0.1f;

        bool _syncBeingHeld;

        bool _justDropped;
        float _dropDuration = 0.5f;
        float _dropTimer;

        Vector3 _syncVelocity;
        Vector3 _syncAngularVelocity;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the PhotonView component attached to this object.
        /// </summary>
        public PhotonView PhotonView { get; set; }

        /// <summary>
        /// Gets the NetworkTransform component used for synchronizing the object's transform.
        /// </summary>
        public NetworkTransform NetworkTransform => networkTransform;

        /// <summary>
        /// Determines if ownership transfer is allowed based on the current state.
        /// </summary>
        public bool IsOwnershipTransferable => PhotonView.AmOwner && ((!_syncBeingHeld && !_syncBeingHeld) || _justDropped);

        /// <summary>
        /// Determines if the local player can request ownership of the object.
        /// </summary>
        public bool IsOwnershipRequestable { get => !PhotonView.AmOwner && PhotonNetwork.Time - LastRequestTime > 3f && PhotonNetwork.LocalPlayer == Demander; }

        /// <summary>
        /// Gets or sets the original parent Transform of the networked object.
        /// </summary>
        public Transform OriginalParent { get => originalParent; set => UpdateOriginalParent(value); }

        /// <summary>
        /// Gets or sets the last time ownership was requested.
        /// </summary>
        public double LastRequestTime { get; set; }

        /// <summary>
        /// Who currently demands the ownership.
        /// </summary>
        public Player Demander { get; set; }

        public bool IsBeingGrabbedRemotely { get; set; }

        #endregion

        #region Unity
        protected override void Awake()
        {
            base.Awake();
            PhotonView = GetComponent<PhotonView>();
        }

        protected virtual void Start()
        {
            networkTransform = new NetworkTransform();
            networkTransform.UseLocal = false;
        }

        protected virtual void OnEnable()
        {
            PhotonNetwork.AddCallbackTarget(this);
        }

        protected override void OnDisable()
        {
            PhotonNetwork.RemoveCallbackTarget(this);
            base.OnDisable();
        }

        public override void Update()
        {
            base.Update();

            CheckForNullOwner();
            HandleJustDrop();

            if (!PhotonView.IsMine)
            {
                if (PhotonView.Owner != null && networkTransform.IsReceivingData)
                    rigid.isKinematic = true;

                networkTransform.UpdateRemote(transform);
                BeingHeld = _syncBeingHeld;
                IsBeingGrabbedRemotely = _syncRemoteGrabbing;
            }
            else
            if (PhotonView.IsMine)
            {
                if (rigid) rigid.isKinematic = wasKinematic;

                networkTransform.UpdateLocal(transform);
                BeingHeld = _syncBeingHeld = heldByGrabbers != null && heldByGrabbers.Count > 0;
                _syncVelocity = rigid.velocity;
                _syncAngularVelocity = rigid.angularVelocity;

                bool remoteGrabActive = _lastRemoteGrabber != null && _lastRemoteGrabber.RemoteGrabbingItem;

                if (!_syncRemoteGrabbing && remoteGrabActive)
                    _remoteFlyTimer = minRemoteFlyTime;

                if (_remoteFlyTimer > 0f)
                    _remoteFlyTimer -= Time.deltaTime;

                if (_syncRemoteGrabbing && !remoteGrabActive && _remoteFlyTimer <= 0f)
                    _remoteFlyTimer = endRemoteFlyDelay;

                IsBeingGrabbedRemotely = _syncRemoteGrabbing = remoteGrabActive || _remoteFlyTimer > 0f;

                if (!_syncRemoteGrabbing)
                    _lastRemoteGrabber = null;
            }
        }


        public override void FixedUpdate()
        {
            if(PhotonView.IsMine)
                base.FixedUpdate();
        }

        #endregion

        #region Base

        /// <summary>
        /// Determines if the object is grabbable. Incluted the Network logic.
        /// </summary>
        /// <returns>True if the object is grabbable, false otherwise.</returns>
        public override bool IsGrabbable()
        {
            // If base isn't grabbable we can bail early
            if (!base.IsGrabbable()) return false;

            // No Photon View attached
            if (PhotonView == null) return true;

            // We own this object. It is Grabbable
            if (PhotonView.IsMine) return true;

            // Not yet connected
            if (!PhotonNetwork.IsConnected) return true;

            return false;
        }

        /// <summary>
        /// Initiates the remote grabbing process for the object. Incluted flyTime calculation logic.
        /// </summary>
        /// <param name="grabbedBy">The grabber that is attempting to grab the object remotely.</param>
        public override void GrabRemoteItem(Grabber grabbedBy)
        {
            base.GrabRemoteItem(grabbedBy);

            if (!PhotonView.IsMine) return;

            _lastRemoteGrabber = grabbedBy;
        }

        /// <summary>
        /// Handles the network logic when the item is grabbed by a grabber.
        /// </summary>
        /// <param name="grabbedBy">The grabber that is grabbing the item.</param>
        public override void GrabItem(Grabber grabbedBy)
        {
            if (transform.parent != null && this.IsSnapped == false)
                UpdateOriginalParent(transform.parent);

            base.GrabItem(grabbedBy);

            _justDropped = false;
        }

        /// <summary>
        /// Handles the network logic when the item is dropped by a grabber.
        /// </summary>
        /// <param name="droppedBy">The grabber that is dropping the item.</param>
        /// <param name="resetVelocity">Whether to reset the velocity of the item upon drop.</param>
        /// <param name="resetParent">Whether to reset the parent of the item upon drop.</param>
        public override void DropItem(Grabber droppedBy, bool resetVelocity, bool resetParent)
        {
            base.DropItem(droppedBy, resetVelocity, resetParent);

            _justDropped = true;
            _dropTimer = _dropDuration;
        }

        #endregion

        #region Public

        /// <summary>
        /// Checks if the PhotonView has a null owner and requests ownership if necessary.
        /// </summary>
        public virtual void CheckForNullOwner()
        {
            // Only master client should check for empty owner
            if (!PhotonNetwork.IsMasterClient) return;

            // No longer requesting ownership since this view is mine
            if (requestingOwnership && PhotonView.AmOwner) requestingOwnership = false;

            // Currently waiting for ownership request
            if (requestingOwnership) return;

            // Master Client should Request Ownership if not yet set. This could be a scene object or if ownership was lost
            if (!PhotonView.AmOwner && PhotonView.Owner == null)
            {
                requestingOwnership = true;
                PhotonView.TransferOwnership(PhotonNetwork.MasterClient);
            }
        }

        #endregion

        #region Protected

        /// <summary>
        /// Manages the state of the item after it has just been dropped.
        /// </summary>
        protected virtual void HandleJustDrop()
        {
            if (_justDropped)
            {
                _dropTimer -= Time.deltaTime;
                if (_dropTimer <= 0)
                    _justDropped = false;
            }
        }

        #endregion

        #region Photon

        /// <summary>
        /// Serializes and deserializes the view for Photon networking.
        /// </summary>
        /// <param name="stream">The PhotonStream to write to or read from.</param>
        /// <param name="info">Information about the message.</param>
        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (networkTransform == null) return;

            if (stream.IsWriting)
            {
                networkTransform.Send(stream);
                stream.SendNext(_syncBeingHeld);
                stream.SendNext(_syncRemoteGrabbing);
                stream.SendNext(_syncVelocity);
                stream.SendNext(_syncAngularVelocity);
            }
            else
            {
                networkTransform.Receive(stream);
                _syncBeingHeld = (bool)stream.ReceiveNext();
                _syncRemoteGrabbing = (bool)stream.ReceiveNext();
                _syncVelocity = (Vector3)stream.ReceiveNext();
                _syncAngularVelocity = (Vector3)stream.ReceiveNext();
            }
        }

        public void OnOwnershipTransfered(PhotonView targetView, Player previousOwner)
        {
            if (targetView.Owner == previousOwner || !targetView.IsMine) return;

            // NOTE: For the future improvemnts check this would actullay help and use.
            //networkTransform._firstTake = true;
            rigid.isKinematic = false;
            rigid.velocity = _syncVelocity;
            rigid.angularVelocity = _syncAngularVelocity;
        }

        public void OnOwnershipRequest(PhotonView targetView, Player requestingPlayer) { }
        public void OnOwnershipTransferFailed(PhotonView targetView, Player senderOfFailedRequest) { }

        #endregion
    }
#endif
}
