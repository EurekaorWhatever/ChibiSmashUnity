using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;

namespace ChibiClash.EditorTools
{
    /// <summary>
    /// Web build only: strips every compute shader kernel. A WebGL 2 browser has no compute shaders
    /// (SystemInfo.supportsComputeShaders is false there), so CameraPose runs the pose model on the CPU backend and these
    /// kernels can never run. They were the largest item of the base download: the Inference Engine's
    /// ConvGeneric.compute alone was 6.51 MB, plus Dense and Broadcast (2026-11-29 build report, build-info.txt).
    /// Every other target (Windows, the editor) keeps them for the GPU backend.
    /// </summary>
    /// <example>Runs by itself during BuildPipeline.BuildPlayer for WebGL; nothing to call.</example>
    public sealed class WebComputeShaderStrip : IPreprocessComputeShaders
    {
        /// <summary>Run late, after any package stripper, so the result is final.</summary>
        public int callbackOrder => 100;

        /// <summary>Removes all variants of <paramref name="kernelName"/> when the build target is WebGL.</summary>
        public void OnProcessComputeShader(ComputeShader shader, string kernelName, IList<ShaderCompilerData> data)
        {
            if (!ShouldStrip(EditorUserBuildSettings.activeBuildTarget)) return;
            data.Clear();
        }

        /// <summary>True for the targets whose players can never run a compute shader (WebGL 2).</summary>
        public static bool ShouldStrip(BuildTarget target) => target == BuildTarget.WebGL;
    }
}
