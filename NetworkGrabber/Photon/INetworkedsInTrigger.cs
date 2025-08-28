using Sirenix.OdinInspector;
using System.Collections.Generic;
using UnityEngine;

namespace SOLA.Photon
{
    /// NOTE: THIS CLASS was referenced from <see cref="GrabbablesInTrigger"/>. You can check the original source for reference or if there is an issue.
    /// 
    /// <summary>
    /// Keeps track of all INetworked objects within this trigger.
    /// </summary>
    public class INetworkedsInTrigger : MonoBehaviour
    {
        #region Fields

        /// <summary>
        /// All INetworked objects in trigger that are nearby.
        /// </summary>
        public Dictionary<Collider, INetworked> NearbyINetworkeds;

        /// <summary>
        /// All nearby INetworked objects that are considered valid (e.g., within range).
        /// </summary>
        public Dictionary<Collider, INetworked> ValidINetworkeds;

        /// <summary>
        /// The closest valid INetworked object.
        /// </summary>
        [ShowInInspector]
        public INetworked ClosestINetworked;

        /// <summary>
        /// All nearby INetworked objects that are considered valid for remote interactions.
        /// </summary>
        public Dictionary<Collider, INetworked> ValidRemoteINetworkeds;

        /// <summary>
        /// Closest valid remote INetworked object.
        /// </summary>
        [ShowInInspector]
        public INetworked ClosestRemoteINetworked;

        /// <summary>
        /// If true, INetworked objects in the trigger will only be considered valid if no objects are in the way between it and this transform.
        /// </summary>
        [Header("Collision Checks")]
        [Tooltip("If true, INetworked objects in the trigger will only be considered valid if no objects are in the way between it and this transform")]
        public bool RaycastRemoteINetworkeds = false;

        /// <summary>
        /// If true, remote INetworkeds must not have any collisions between the Main Camera and the remote INetworked we are trying to reach. This can help prevent interactions through walls or around corners.
        /// </summary>
        [Tooltip("If true, Remote INetworkeds must not have any collisions between the Main Camera and the Remote INetworked we are trying to reach. This can help prevent interactions through walls or around corners.")]
        public bool RemoteINetworkedsMustBeVisible = false;

        /// <summary>
        /// If RaycastRemoteINetworkeds is true, use these layers to detect collisions between the player and the potential INetworked object. By default only looking for collisions on the "Default" layer.
        /// </summary>
        [Tooltip("If RaycastRemoteINetworkeds is true, use these layers to detect collisions between the player and the potential INetworked object. By Default only looking for collisions on the 'Default' layer")]
        public LayerMask RemoteCollisionLayers = 1;

        protected INetworked closest;
        float _lastDistance;
        float _thisDistance;
        Transform _eyeTransform;

        #endregion

        #region Unity

        protected virtual void Start()
        {
            NearbyINetworkeds = new Dictionary<Collider, INetworked>();
            ValidINetworkeds = new Dictionary<Collider, INetworked>();
            ValidRemoteINetworkeds = new Dictionary<Collider, INetworked>();

            if (Camera.main != null) _eyeTransform = Camera.main.transform;
        }

        protected virtual void Update()
        {
            UpdateClosestINetworked();
            UpdateClosestRemoteINetworkeds();
        }

        protected virtual void OnTriggerEnter(Collider other)
        {
            var inetworked = other.GetComponent<INetworked>();
            if (inetworked != null)
                AddNearbyINetworked(other, inetworked);
        }

        protected virtual void OnTriggerExit(Collider other)
        {
            var inetworked = other.GetComponent<INetworked>();
            if (inetworked != null)
                RemoveNearbyINetworked(other, inetworked);
        }

        #endregion

        #region Public

        /// <summary>
        /// Gets the closest INetworked object.
        /// </summary>
        /// <param name="inetworkeds">The dictionary of INetworked objects.</param>
        /// <param name="remoteOnly">If true, consider only remote INetworkeds.</param>
        /// <param name="raycastCheck">If true, perform a raycast check.</param>
        /// <returns>The closest INetworked object.</returns>
        public virtual INetworked GetClosestINetworked(Dictionary<Collider, INetworked> inetworkeds, bool remoteOnly = false, bool raycastCheck = false)
        {
            closest = null;
            _lastDistance = 9999f;

            if (inetworkeds == null)
                return null;

            foreach (var kvp in inetworkeds)
            {
                if (kvp.Value == null)
                    continue;

                _thisDistance = Vector3.Distance(kvp.Value.PhotonView.transform.position, transform.position);
                if (_thisDistance < _lastDistance)
                {
                    if (raycastCheck)
                    {
                        if (CheckObjectBetweenINetworked(transform.position, kvp.Value))
                            continue;

                        if (RemoteINetworkedsMustBeVisible && _eyeTransform != null)
                        {
                            if (CheckObjectBetweenINetworked(_eyeTransform.position, kvp.Value))
                                continue;
                        }
                    }

                    _lastDistance = _thisDistance;
                    closest = kvp.Value;
                }
            }

            return closest;
        }

        /// <summary>
        /// Checks if there is an object/collision between the starting transform and the INetworked object.
        /// </summary>
        /// <param name="startingPosition">The starting position.</param>
        /// <param name="theINetworked">The INetworked object.</param>
        /// <returns>True if there is an object between the starting position and the INetworked position, otherwise false.</returns>
        public virtual bool CheckObjectBetweenINetworked(Vector3 startingPosition, INetworked theINetworked)
        {
            if (Physics.Linecast(startingPosition, theINetworked.PhotonView.transform.position, out var hit, RemoteCollisionLayers, QueryTriggerInteraction.Ignore))
            {
                float hitDistance = Vector3.Distance(startingPosition, hit.point);
                if (hit.collider.gameObject != theINetworked.PhotonView.gameObject)
                {
                    if (hitDistance > 0.09f)
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gets valid INetworked objects.
        /// </summary>
        /// <param name="inetworkeds">The dictionary of INetworked objects.</param>
        /// <returns>A dictionary of valid INetworked objects.</returns>
        public void GetValidINetworkeds(Dictionary<Collider, INetworked> inetworkeds)
        {
            ValidINetworkeds.Clear();

            foreach (var kvp in inetworkeds)
            {
                if (IsValidINetworked(kvp.Key, kvp.Value) && !ValidINetworkeds.ContainsKey(kvp.Key))
                    ValidINetworkeds.Add(kvp.Key, kvp.Value);
            }
        }

        /// <summary>
        /// Sanitizes the INetworked objects in place.
        /// </summary>
        /// <param name="inetworkeds">The dictionary of INetworked objects.</param>
        public virtual void SanitizeINetworkeds(Dictionary<Collider, INetworked> inetworkeds)
        {
            // List to hold keys for removal
            List<Collider> keysToRemove = new List<Collider>();

            if (inetworkeds == null)
                return;

            foreach (var g in inetworkeds)
            {
                // If the key (Collider) is null or not enabled, mark it for removal
                if (g.Key == null || !g.Key.enabled)
                {
                    keysToRemove.Add(g.Key);
                }
            }

            // Remove the marked keys after iteration
            foreach (var key in keysToRemove)
            {
                inetworkeds.Remove(key);
            }
        }

        /// <summary>
        /// Adds a nearby INetworked object.
        /// </summary>
        /// <param name="col">The collider.</param>
        /// <param name="inetworked">The INetworked object.</param>
        public virtual void AddNearbyINetworked(Collider col, INetworked inetworked)
        {
            if (NearbyINetworkeds == null)
                NearbyINetworkeds = new Dictionary<Collider, INetworked>();

            if (inetworked != null && !NearbyINetworkeds.ContainsKey(col))
                NearbyINetworkeds.Add(col, inetworked);
        }

        /// <summary>
        /// Removes a nearby INetworked object.
        /// </summary>
        /// <param name="col">The collider.</param>
        /// <param name="inetworked">The INetworked object.</param>
        public virtual void RemoveNearbyINetworked(Collider col, INetworked inetworked)
        {
            if (inetworked != null && NearbyINetworkeds != null && NearbyINetworkeds.ContainsKey(col))
                NearbyINetworkeds.Remove(col);
        }

        /// <summary>
        /// Removes a nearby INetworked object.
        /// </summary>
        /// <param name="inetworked">The INetworked object.</param>
        public virtual void RemoveNearbyINetworked(INetworked inetworked)
        {
            if (inetworked != null)
            {
                foreach (var x in NearbyINetworkeds)
                {
                    if (x.Value == inetworked)
                    {
                        NearbyINetworkeds.Remove(x.Key);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Adds a valid remote INetworked object.
        /// </summary>
        /// <param name="col">The collider.</param>
        /// <param name="inetworked">The INetworked object.</param>
        public virtual void AddValidRemoteINetworked(Collider col, INetworked inetworked)
        {
            if (col == null || inetworked == null)
                return;

            if (ValidRemoteINetworkeds == null)
                ValidRemoteINetworkeds = new Dictionary<Collider, INetworked>();

            try
            {
                if (!ValidRemoteINetworkeds.ContainsKey(col))
                    ValidRemoteINetworkeds.Add(col, inetworked);
            }
            catch (System.Exception e)
            {
                Debug.Log($"Could not add Collider {col.transform.name} {e.Message}");
            }
        }

        /// <summary>
        /// Removes a valid remote INetworked object.
        /// </summary>
        /// <param name="col">The collider.</param>
        /// <param name="inetworked">The INetworked object.</param>
        public virtual void RemoveValidRemoteINetworked(Collider col, INetworked inetworked)
        {
            if (inetworked != null && ValidRemoteINetworkeds != null && ValidRemoteINetworkeds.ContainsKey(col))
                ValidRemoteINetworkeds.Remove(col);
        }

        #endregion

        #region Private

        /// <summary>
        /// Updates the closest INetworked object.
        /// </summary>
        protected virtual void UpdateClosestINetworked()
        {
            SanitizeINetworkeds(NearbyINetworkeds);
            GetValidINetworkeds(NearbyINetworkeds);
            ClosestINetworked = GetClosestINetworked(ValidINetworkeds);
        }

        /// <summary>
        /// Updates the closest remote INetworked objects.
        /// </summary>
        protected virtual void UpdateClosestRemoteINetworkeds()
        {
            ClosestRemoteINetworked = GetClosestINetworked(ValidRemoteINetworkeds, true, RaycastRemoteINetworkeds);

            if (ClosestINetworked != null)
                ClosestRemoteINetworked = null;
        }

        /// <summary>
        /// Determines whether the specified INetworked object is valid.
        /// </summary>
        /// <param name="col">The collider.</param>
        /// <param name="inetworked">The INetworked object.</param>
        /// <returns>True if the specified INetworked object is valid, otherwise false.</returns>
        protected virtual bool IsValidINetworked(Collider col, INetworked inetworked)
        {
            return col != null && inetworked != null;
        }

        #endregion
    }
}
