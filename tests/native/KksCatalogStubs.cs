// Test-only stand-ins for host identity providers. Catalog and SceneWalk are the
// exact product source; geometry, traversal and UGUI use the real Unity runtime.
using System.Collections.Generic;
using UnityEngine;
public class ChaControl : MonoBehaviour
{
    public bool loadEnd = true;
    public Status fileStatus = new Status();
    public sealed class Status { public int coordinateType; }
}
namespace Studio
{
    public class TreeNodeObject : MonoBehaviour { public TreeNodeObject parent; public bool visible = true; public string textName = "Workspace item"; }
    public class TreeNodeCtrl { public TreeNodeObject[] selectNodes = new TreeNodeObject[0]; }
    public class ObjectCtrlInfo { public ObjectInfo objectInfo = new ObjectInfo(); public TreeNodeObject treeNodeObject; }
    public class ObjectInfo { public int dicKey; }
    public class OCIItem : ObjectCtrlInfo { public GameObject objectItem; }
    public class OCIChar : ObjectCtrlInfo { public ChaControl charInfo; }
    public class Studio { public static Studio Instance; public TreeNodeCtrl treeNodeCtrl = new TreeNodeCtrl(); public Dictionary<int, ObjectCtrlInfo> dicObjectCtrl = new Dictionary<int, ObjectCtrlInfo>(); }
}
namespace KKAPI.Utilities
{
    public class ReadOnlyDictionary<T, U> : Dictionary<T, U> { }
}
namespace ExtensibleSaveFormat
{
    // Container only. Actual host callbacks are covered by KKS builds/user tests.
    public sealed class PluginData { public int version; public Dictionary<string, object> data; }
}
namespace KKAPI.Studio
{
    public static class StudioAPI { public static bool InsideStudio = true; }
}
