using System.IO;
using System.Xml;
using UnityEditor.Android;

namespace Amazing3D.Editor
{
    // Unity's OpenXR MetaQuestSupport injects EYE_TRACKING whenever Quest Pro is in Target Devices.
    // Amazing3D does not use eye tracking, so strip the unused permission/feature from the final manifest.
    public class StripEyeTrackingPermission : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 999;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifestPath)) return;

            var doc = new XmlDocument();
            doc.Load(manifestPath);

            const string androidNs = "http://schemas.android.com/apk/res/android";
            bool changed = false;

            changed |= RemoveMatchingNodes(doc, "//uses-permission", androidNs, "com.oculus.permission.EYE_TRACKING");
            changed |= RemoveMatchingNodes(doc, "//uses-feature", androidNs, "oculus.software.eye_tracking");

            if (changed)
            {
                doc.Save(manifestPath);
                UnityEngine.Debug.Log("[Amazing3D] Stripped unused EYE_TRACKING permission/feature from AndroidManifest.xml");
            }
        }

        static bool RemoveMatchingNodes(XmlDocument doc, string xpath, string androidNs, string targetName)
        {
            XmlNodeList nodes = doc.SelectNodes(xpath);
            if (nodes == null) return false;

            bool removed = false;
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                XmlNode node = nodes[i];
                XmlAttribute nameAttr = node.Attributes?["name", androidNs] ?? node.Attributes?["android:name"];
                if (nameAttr != null && nameAttr.Value == targetName && node.ParentNode != null)
                {
                    node.ParentNode.RemoveChild(node);
                    removed = true;
                }
            }
            return removed;
        }
    }
}
