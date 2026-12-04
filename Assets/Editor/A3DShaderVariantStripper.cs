// Amazing3D: cuts Dither 3D shader variants out of player builds (Quest and PC) to shorten build time.
// The editor's Play mode is unaffected: this only runs when building a player.
//
// The game always forces DITHERCOL_GRAYSCALE on (AmazingMazeBuilder3D.ConfigureCameraAndGlobalDither and
// Dither3DGlobalProperties colorMode = Grayscale) and never turns on DEBUG_FRACTAL, so the build drops:
//   * every variant with DITHERCOL_RGB, DITHERCOL_CMYK or DEBUG_FRACTAL (all Dither 3D shaders)
//   * Opaque/Cutout forward variants with no DITHERCOL keyword at all
// INVERSE_DOTS, QUANTIZE_LAYERS and RADIAL_COMPENSATION are toggled at runtime, so both states are kept.
// To ship RGB/CMYK dithering or the fractal debug view, set Enabled to false.
using System.Collections.Generic;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

class A3DShaderVariantStripper : IPreprocessShaders
{
    static readonly bool Enabled = true;
    static readonly bool Verbose = false; // true = log kept/total variant counts per shader pass during builds

    public int callbackOrder => 0;

    static readonly ShaderKeyword Gray = new ShaderKeyword("DITHERCOL_GRAYSCALE");
    static readonly ShaderKeyword[] Unused =
    {
        new ShaderKeyword("DITHERCOL_RGB"),
        new ShaderKeyword("DITHERCOL_CMYK"),
        new ShaderKeyword("DEBUG_FRACTAL"),
    };

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (!Enabled || shader == null || !shader.name.StartsWith("Dither 3D/")) return;

        bool needsGray = (shader.name == "Dither 3D/Opaque" || shader.name == "Dither 3D/Cutout") &&
                         (snippet.passType == PassType.ForwardBase || snippet.passType == PassType.ForwardAdd ||
                          snippet.passType == PassType.Deferred);

        int before = data.Count;
        for (int i = data.Count - 1; i >= 0; i--)
        {
            ShaderKeywordSet set = data[i].shaderKeywordSet;
            bool strip = needsGray && !set.IsEnabled(Gray);
            for (int k = 0; !strip && k < Unused.Length; k++)
                if (set.IsEnabled(Unused[k])) strip = true;
            if (strip) data.RemoveAt(i);
        }

        if (Verbose && before != data.Count)
            Debug.Log($"[A3DShaderStrip] {shader.name} {snippet.passName} {snippet.passType} {snippet.shaderType}: kept {data.Count} of {before}");
    }
}
