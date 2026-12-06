// Multiplayer (2026-12): the Quest build needs these Android permissions for local play.
// Amazing3D has no custom AndroidManifest.xml (the OpenXR / Meta features write their own
// entries into the generated one), so this adds them to the generated Gradle project instead:
// INTERNET (Unity only adds it on its own for some APIs; Player Settings "Internet Access" is
// "Auto"), network / Wi-Fi state, and CHANGE_WIFI_MULTICAST_STATE for the multicast lock that
// Mirror's LAN discovery takes on Android (without it the Quest never hears the host).

using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

public class A3DAndroidNetworkPermissions : IPostGenerateGradleAndroidProject {
  public int callbackOrder { get { return 100; } }

  static readonly string[] Permissions = {
    "android.permission.INTERNET",
    "android.permission.ACCESS_NETWORK_STATE",
    "android.permission.ACCESS_WIFI_STATE",
    "android.permission.CHANGE_WIFI_MULTICAST_STATE",
  };

  const string AndroidNs = "http://schemas.android.com/apk/res/android";

  public void OnPostGenerateGradleAndroidProject(string path) {
    string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
    if (!File.Exists(manifest)) {
      Debug.LogWarning("[A3DAndroidNetworkPermissions] no manifest at " + manifest + ": multiplayer permissions not added");
      return;
    }
    var doc = new XmlDocument();
    doc.Load(manifest);
    XmlElement root = doc.DocumentElement;
    var have = new System.Collections.Generic.HashSet<string>();
    foreach (XmlNode n in root.SelectNodes("uses-permission")) {
      var e = n as XmlElement;
      if (e != null) have.Add(e.GetAttribute("name", AndroidNs));
    }
    int added = 0;
    foreach (string p in Permissions) {
      if (have.Contains(p)) continue;
      XmlElement e = doc.CreateElement("uses-permission");
      e.SetAttribute("name", AndroidNs, p);
      root.PrependChild(e);
      added++;
    }
    if (added > 0) {
      doc.Save(manifest);
      Debug.Log("[A3DAndroidNetworkPermissions] added " + added + " multiplayer permissions to the Android manifest");
    }
  }
}
