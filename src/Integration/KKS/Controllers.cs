using System;
using FleshSqueeze.Runtime;
using FleshSqueeze.Persistence;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using UnityEngine;
using UniRx;

namespace FleshSqueeze.Integration.KKS
{
    public sealed class CharacterController : CharaCustomFunctionController
    {
        bool loaded;
        ExtensibleSaveFormat.PluginData lastCard;
        internal bool Loaded => loaded;
        internal void RememberCard(ChaFile file)
        {
            if (ReferenceEquals(file, ChaFileControl))
            {
                lastCard = GetExtendedData(false);
                lastFile = ChaFileControl.charaFileName;
            }
        }
        string runtimeOwner, lastFile;
        IDisposable coordinateSubscription;
        int coordinateRevision;
        protected override void Awake()
        {
            base.Awake();
            // Slot switching is a separate KKSAPI event from loading a card.
            coordinateSubscription = CurrentCoordinate.Skip(1).Subscribe(_ => ScheduleCoordinateRefresh());
        }

        void ScheduleCoordinateRefresh()
        {
            StartCoroutine(RefreshCoordinate(++coordinateRevision));
        }

        System.Collections.IEnumerator RefreshCoordinate(int revision)
        {
            yield return null;
            yield return null;
            var p = Plugin.Instance;
            if (revision != coordinateRevision || p == null || ChaControl == null)
                yield break;
            p.Window.ClearAuthorState(Owner);
            p.Engine.Catalog.Owners[Owner] = ChaControl.transform;
            p.QueueRefresh();
        }

        string Owner
        {
            get
            {
                return Catalog.CharacterOwner(ChaControl);
            }
        }

        protected override void OnReload(GameMode mode, bool maintainState)
        {
            var p = Plugin.Instance;
            if (p == null)
                return;
            coordinateRevision++;
            p.Window.FlushAuthorEdits();
            p.Window.ClearAuthorState(Owner);
            p.Engine.Catalog.Owners[Owner] = ChaControl.transform;
            runtimeOwner = Owner;
            p.QueueRefresh();
            var data = GetExtendedData(mode == GameMode.Maker);
            bool studio = KKAPI.Studio.StudioAPI.InsideStudio;
            bool preserve = loaded && maintainState || studio && (loaded ? ReferenceEquals(lastCard, data) && lastFile == ChaFileControl.charaFileName : p.Store.HasSceneData(Owner));
            lastFile = ChaFileControl.charaFileName;
            lastCard = data;
            p.Store.Trace("reload " + Owner + " " + mode + " preserve=" + preserve + " data=" + (data != null));
            if (!preserve)
                p.Store.QueueCharacter(Owner, data, false, studio && !loaded);
            loaded = true;
        }

        protected override void OnCardBeingSaved(GameMode mode)
        {
            var p = Plugin.Instance;
            if (KKAPI.Studio.StudioAPI.InsideStudio)
                return; // Studio exports may serialize a detached ChaFile and dispatch to every controller.
            if (p != null)
                p.Try(() =>
                {
                    p.Store.FlushLoads();
                    p.Window.FlushAuthorEdits();
                    p.Store.RequireReadable(Owner);
                    var document = p.Store.Character(Owner);
                    SetExtendedData(p.Store.Pack(document));
                    p.Store.RecordSave("character", Owner, document);
                });
        }

        protected override void OnCoordinateBeingLoaded(ChaFileCoordinate coordinate, bool maintainState)
        {
            var p = Plugin.Instance;
            if (p == null)
                return;
            p.Window.ClearAuthorState(Owner);
            p.Engine.Catalog.Owners[Owner] = ChaControl.transform;
            if (!maintainState)
                p.Store.QueueCharacter(Owner, GetCoordinateExtendedData(coordinate), true);
            ScheduleCoordinateRefresh();
        }

        protected override void OnCoordinateBeingSaved(ChaFileCoordinate coordinate)
        {
            var p = Plugin.Instance;
            if (p != null)
                p.Try(() =>
                {
                    p.Store.FlushLoads();
                    p.Window.FlushAuthorEdits();
                    p.Store.RequireReadable(Owner);
                    var document = p.Store.Character(Owner, true);
                    SetCoordinateExtendedData(coordinate, p.Store.Pack(document));
                    p.Store.RecordSave("coordinate", Owner, document);
                });
        }

        protected override void OnDestroy()
        {
            coordinateRevision++;
            if (coordinateSubscription != null)
                coordinateSubscription.Dispose();
            if (Plugin.Instance != null)
            {
                if (runtimeOwner != null)
                {
                    Plugin.Instance.Window.ClearAuthorState(runtimeOwner);
                    Plugin.Instance.Try(() => Plugin.Instance.Store.RemoveOwner(runtimeOwner));
                }

                Plugin.Instance.QueueRefresh();
            }

            base.OnDestroy();
        }
    }

    public sealed class SceneController : SceneCustomFunctionController
    {
        protected override void OnSceneSave()
        {
            var p = Plugin.Instance;
            if (p != null)
                p.Try(() =>
                {
                    p.Store.FlushLoads();
                    p.Window.FlushAuthorEdits();
                    p.Store.RequireReadable(null);
                    var d = p.Store.SceneSnapshot(p.Engine.Catalog.StudioMap(true));
                    SetExtendedData(p.Store.Pack(d));
                    p.Store.RecordSave("scene", "", d);
                });
        }

        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, global::Studio.ObjectCtrlInfo> loadedItems)
        {
            var p = Plugin.Instance;
            if (p == null)
                return;
            p.Window.ClearAuthorState();
            if (operation == SceneOperationKind.Clear)
            {
                p.Store.CancelLoads();
                p.Engine.Release();
                p.Engine.State = new Core.DocumentState();
            }

            if (operation != SceneOperationKind.Clear)
                p.Try(() =>
                {
                    var map = p.Engine.Catalog.StudioMap(false, loadedItems);
                    p.Store.QueueScene(GetExtendedData(), map, operation == SceneOperationKind.Load);
                });
            p.QueueRefresh();
        }

        protected override void OnObjectsCopied(ReadOnlyDictionary<int, global::Studio.ObjectCtrlInfo> copiedItems)
        {
            var p = Plugin.Instance;
            if (p == null)
                return;
            p.Try(() =>
            {
                p.Store.FlushLoads();
                p.Window.FlushAuthorEdits();
                var map = p.Engine.Catalog.StudioMap(false, copiedItems);
                var save = p.Engine.Catalog.StudioMap(true);
                var ids = new System.Collections.Generic.HashSet<string>();
                foreach (var t in p.Engine.State.Targets)
                    if (save.ContainsKey(t.Mesh.Owner) && map.ContainsKey(save[t.Mesh.Owner]))
                        ids.Add(t.Id);
                var d = p.Store.Select(t => ids.Contains(t.Id), b => ids.Contains(b.TargetId), o => true);
                foreach (var pair in save)
                    if (pair.Key.StartsWith("char:") && map.ContainsKey(pair.Value) && !d.Owners.Exists(x => x.Owner == pair.Key))
                        d.Owners.Add(new Core.OwnerSettings { Owner = pair.Key, Enabled = p.Engine.OwnerEnabled(pair.Key) });
                Store.RemapOwners(d, save);
                var remap = new System.Collections.Generic.Dictionary<string, string>();
                foreach (var pair in save)
                    remap[pair.Value] = pair.Key;
                foreach (var pair in map)
                    remap[pair.Key] = pair.Value;
                Store.RemapOwners(d, remap);
                p.Store.LoadScene(d, false, map.Values);
                p.QueueRefresh();
            });
        }

        protected override void OnObjectDeleted(global::Studio.ObjectCtrlInfo deletedObject)
        {
            if (Plugin.Instance != null)
            {
                var character = deletedObject as global::Studio.OCIChar;
                string owner = character != null && character.charInfo != null ? Catalog.CharacterOwner(character.charInfo) : "oci:" + deletedObject.objectInfo.dicKey;
                Plugin.Instance.Try(() => Plugin.Instance.Store.RemoveOwner(owner));
                Plugin.Instance.QueueRefresh();
            }
        }
    }
}
