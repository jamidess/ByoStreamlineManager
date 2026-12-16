using ByoStreamline.Core.Catalog;
using ByoStreamline.Core.Discovery;

namespace ByoStreamline.Core.Tests;

public sealed class SystemInfoProbeTests
{
    [Theory]
    [InlineData("NVIDIA GeForce RTX 5090", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA GeForce RTX 5070 Ti", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA GeForce RTX 4090", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA RTX 4000 Ada Generation", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA RTX PRO 6000 Blackwell", FeaturePreset.Rtx4050Full)]
    [InlineData("NVIDIA GeForce RTX 3080 Ti", FeaturePreset.Rtx2030Recommended)]
    [InlineData("NVIDIA GeForce RTX 2070 SUPER", FeaturePreset.Rtx2030Recommended)]
    [InlineData("NVIDIA RTX A5000", FeaturePreset.Rtx2030Recommended)]
    [InlineData("Quadro RTX 4000", FeaturePreset.Rtx2030Recommended)]
    [InlineData("NVIDIA TITAN RTX", FeaturePreset.Rtx2030Recommended)]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", FeaturePreset.ReflexOnly)]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", FeaturePreset.ReflexOnly)]
    [InlineData("NVIDIA GeForce GTX 970", FeaturePreset.ReflexOnly)]
    public void DetectRecommendedPreset_MapsNvidiaGpuGenerationsAccurately(string gpuName, FeaturePreset expected)
    {
        Assert.Equal(expected, SystemInfoProbe.DetectRecommendedPreset([gpuName]));
    }

    [Fact]
    public void DetectRecommendedPreset_HybridLaptopPrioritizesDiscreteNvidiaGpu()
    {
        var preset = SystemInfoProbe.DetectRecommendedPreset([
            "Intel(R) UHD Graphics",
            "NVIDIA GeForce RTX 4070 Laptop GPU",
        ]);

        Assert.Equal(FeaturePreset.Rtx4050Full, preset);
    }

    [Fact]
    public void DetectRecommendedPreset_NonNvidiaGpuReturnsNull()
    {
        var preset = SystemInfoProbe.DetectRecommendedPreset(["AMD Radeon RX 7900 XTX"]);
        Assert.Null(preset);
    }
}
