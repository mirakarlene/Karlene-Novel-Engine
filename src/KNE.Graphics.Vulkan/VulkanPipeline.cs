// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using Silk.NET.Vulkan;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    private DevicePrograms programs = null!;
    private DescriptorSetLayout setLayout => programs.SetLayout;
    private DescriptorPool descriptors;
    private PipelineLayout layout => programs.Layout;
    private Sampler sampler => programs.Sampler;
    private readonly record struct Resident(DescriptorSet Descriptor, SkiaSharp.GRVkImageInfo Info, int Width, int Height, TextureLease Lease);
    private Dictionary<Asset, Resident> textures = new();
    private const ShaderStageFlags Stages = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;

    // At most one immutable program pair per device. Do not retain an
    // output, window, project descriptor, command buffer or Skia context.
    // All borrowers use the same fixed vertex and blending ABI.
    internal sealed class DevicePrograms(Vk api, Device owner, ShaderPair shaders, bool linear) : IDisposable
    {
        private readonly byte[] vertex = shaders.Vertex.ToArray(), fragment = shaders.Fragment.ToArray();
        internal DescriptorSetLayout SetLayout;
        internal PipelineLayout Layout;
        internal Sampler Sampler;
        internal ShaderModule Vertex, Fragment;
        internal Pass Scene, Display;

        internal bool Matches(ShaderPair pair, bool hdr) => linear == hdr &&
            pair.Vertex.AsSpan().SequenceEqual(vertex) && pair.Fragment.AsSpan().SequenceEqual(fragment);

        public void Dispose()
        {
            void Destroy(Pass pass)
            {
                if (pass.Pipeline.Handle != 0) api.DestroyPipeline(owner, pass.Pipeline, null);
                if (pass.Render.Handle != 0) api.DestroyRenderPass(owner, pass.Render, null);
            }
            Destroy(Display);
            Destroy(Scene);
            if (Fragment.Handle != 0) api.DestroyShaderModule(owner, Fragment, null);
            if (Vertex.Handle != 0) api.DestroyShaderModule(owner, Vertex, null);
            if (Sampler.Handle != 0) api.DestroySampler(owner, Sampler, null);
            if (Layout.Handle != 0) api.DestroyPipelineLayout(owner, Layout, null);
            if (SetLayout.Handle != 0) api.DestroyDescriptorSetLayout(owner, SetLayout, null);
        }
    }

    private void BindPrograms(ShaderPair shaders)
    {
        // A previous output relinquishes exclusive ownership only after
        // all commands retire. A changed binary invalidates both passes.
        if (driver.Programs is { } cached && cached.Matches(shaders, LinearOutput))
        {
            programs = cached;
            OutputLog.Write?.Invoke("programs=reused");
            return;
        }
        driver.Programs?.Dispose();
        driver.Programs = null;
        programs = new(vk, device, shaders, LinearOutput);
        try
        {
            CreateLayout();
            programs.Vertex = Shader(shaders.Vertex);
            programs.Fragment = Shader(shaders.Fragment);
            programs.Scene = CreatePass(Sdr);
            if (LinearOutput) programs.Display = CreatePass(Linear);
        }
        catch { programs.Dispose(); throw; }
        driver.Programs = programs;
        OutputLog.Write?.Invoke("programs=created");
    }

    private void CreateLayout()
    {
        var binding = new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.FragmentBit);
        var setInfo = new DescriptorSetLayoutCreateInfo(StructureType.DescriptorSetLayoutCreateInfo,
            bindingCount: 1, pBindings: &binding);
        Check(vk.CreateDescriptorSetLayout(device, &setInfo, null, out var descriptorLayout), "texture layout");
        programs.SetLayout = descriptorLayout;
        var range = new PushConstantRange(Stages, 0, (uint)sizeof(QuadParams));
        var set = setLayout;
        var info = new PipelineLayoutCreateInfo(StructureType.PipelineLayoutCreateInfo, setLayoutCount: 1, pSetLayouts: &set,
            pushConstantRangeCount: 1, pPushConstantRanges: &range);
        Check(vk.CreatePipelineLayout(device, &info, null, out var pipelineLayout), "layout");
        programs.Layout = pipelineLayout;
        const SamplerAddressMode clamp = SamplerAddressMode.ClampToEdge;
        var sampleInfo = new SamplerCreateInfo(StructureType.SamplerCreateInfo, magFilter: Silk.NET.Vulkan.Filter.Linear,
            minFilter: Silk.NET.Vulkan.Filter.Linear, addressModeU: clamp, addressModeV: clamp, addressModeW: clamp);
        Check(vk.CreateSampler(device, &sampleInfo, null, out var created), "sampler");
        programs.Sampler = created;
    }

    private void Layout(uint count)
    {
        var size = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, count);
        var poolInfo = new DescriptorPoolCreateInfo(StructureType.DescriptorPoolCreateInfo, flags: DescriptorPoolCreateFlags.FreeDescriptorSetBit, maxSets: count,
            poolSizeCount: 1, pPoolSizes: &size);
        Check(vk.CreateDescriptorPool(device, &poolInfo, null, out descriptors), "descriptors");
        releases.Push(() => vk.DestroyDescriptorPool(device, descriptors, null));
    }

    private DescriptorSet Bind(ImageView view, DescriptorSet set = default)
    {
        var source = setLayout;
        var info = new DescriptorSetAllocateInfo(StructureType.DescriptorSetAllocateInfo, descriptorPool: descriptors,
            descriptorSetCount: 1, pSetLayouts: &source);
        if (set.Handle == 0) Check(vk.AllocateDescriptorSets(device, &info, out set), "texture descriptor");
        var image = new DescriptorImageInfo(sampler, view, ImageLayout.ShaderReadOnlyOptimal);
        var write = new WriteDescriptorSet(StructureType.WriteDescriptorSet, dstSet: set, descriptorCount: 1,
            descriptorType: DescriptorType.CombinedImageSampler, pImageInfo: &image);
        vk.UpdateDescriptorSets(device, 1, &write, 0, null);
        return set;
    }

    private ShaderModule Shader(byte[] code)
    {
        fixed (byte* bytes = code)
        {
            var info = new ShaderModuleCreateInfo(StructureType.ShaderModuleCreateInfo,
                codeSize: (nuint)code.Length, pCode: (uint*)bytes);
            Check(vk.CreateShaderModule(device, &info, null, out var module), "SPIR-V");
            return module;
        }
    }

    internal record struct Pass(RenderPass Render, Pipeline Pipeline);

    private Pass CreatePass(Format format)
    {
        var color = new AttachmentDescription(format: format, samples: SampleCountFlags.Count1Bit,
            loadOp: AttachmentLoadOp.Clear, storeOp: AttachmentStoreOp.Store, stencilLoadOp: AttachmentLoadOp.DontCare,
            stencilStoreOp: AttachmentStoreOp.DontCare, finalLayout: ImageLayout.ColorAttachmentOptimal);
        var reference = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var stage = new SubpassDescription(colorAttachmentCount: 1, pColorAttachments: &reference);
        // The acquire semaphore is waited at color output. The implicit
        // initial layout transition must be ordered after that wait as well.
        var dependency = new SubpassDependency(Vk.SubpassExternal, 0, PipelineStageFlags.ColorAttachmentOutputBit,
            PipelineStageFlags.ColorAttachmentOutputBit, 0, AccessFlags.ColorAttachmentWriteBit);
        var passInfo = new RenderPassCreateInfo(StructureType.RenderPassCreateInfo, attachmentCount: 1, pAttachments: &color,
            subpassCount: 1, pSubpasses: &stage, dependencyCount: 1, pDependencies: &dependency);
        Check(vk.CreateRenderPass(device, &passInfo, null, out var render), "render pass");
        return new(render, default);
    }

    // Framebuffer creation needs the render pass, but the graphics pipeline
    // can be prepared independently before the first acquire.
    private void EnsurePrograms()
    {
        if (scenePass.Pipeline.Handle != 0 && displayPass.Pipeline.Handle != 0) return;
        if (scenePass.Pipeline.Handle == 0) programs.Scene = scenePass = Compile(scenePass.Render);
        if (!LinearOutput) displayPass = scenePass;
        else if (displayPass.Pipeline.Handle == 0) programs.Display = displayPass = Compile(displayPass.Render);
        Sample("pipelines");
    }

    private Pass Compile(RenderPass render)
    {
        var inputs = new PipelineVertexInputStateCreateInfo(StructureType.PipelineVertexInputStateCreateInfo);
        var assembly = new PipelineInputAssemblyStateCreateInfo(StructureType.PipelineInputAssemblyStateCreateInfo,
            topology: PrimitiveTopology.TriangleStrip);
        var view = new PipelineViewportStateCreateInfo(StructureType.PipelineViewportStateCreateInfo,
            viewportCount: 1, scissorCount: 1);
        var raster = new PipelineRasterizationStateCreateInfo(StructureType.PipelineRasterizationStateCreateInfo, lineWidth: 1);
        var samples = new PipelineMultisampleStateCreateInfo(StructureType.PipelineMultisampleStateCreateInfo,
            rasterizationSamples: SampleCountFlags.Count1Bit);
        // PNGs and solid colors are already premultiplied. Multiplying by
        // source alpha again would darken the sprite and panel edges.
        var blend = new PipelineColorBlendAttachmentState(true, BlendFactor.One, BlendFactor.OneMinusSrcAlpha,
            BlendOp.Add, BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendOp.Add, (ColorComponentFlags)15);
        var blends = new PipelineColorBlendStateCreateInfo(StructureType.PipelineColorBlendStateCreateInfo,
            attachmentCount: 1, pAttachments: &blend);
        var dynamic = stackalloc DynamicState[2] { DynamicState.Scissor, DynamicState.Viewport };
        var dynamicState = new PipelineDynamicStateCreateInfo(StructureType.PipelineDynamicStateCreateInfo,
            dynamicStateCount: 2, pDynamicStates: dynamic);
        fixed (byte* main = "main\0"u8)
        {
            var shaders = stackalloc PipelineShaderStageCreateInfo[2];
            shaders[0] = new(StructureType.PipelineShaderStageCreateInfo, stage: ShaderStageFlags.VertexBit, module: programs.Vertex, pName: main);
            shaders[1] = new(StructureType.PipelineShaderStageCreateInfo, stage: ShaderStageFlags.FragmentBit, module: programs.Fragment, pName: main);
            var info = new GraphicsPipelineCreateInfo(StructureType.GraphicsPipelineCreateInfo, stageCount: 2, pStages: shaders,
                pVertexInputState: &inputs, pInputAssemblyState: &assembly, pViewportState: &view, pRasterizationState: &raster,
                pMultisampleState: &samples, pColorBlendState: &blends, pDynamicState: &dynamicState, layout: layout, renderPass: render);
            Check(vk.CreateGraphicsPipelines(device, default, 1, &info, null, out var pipeline), "graphics pipeline");
            return new(render, pipeline);
        }
    }

    private Framebuffer Frame(Pass pass, ImageView view)
    {
        var info = new FramebufferCreateInfo(StructureType.FramebufferCreateInfo, renderPass: pass.Render,
            attachmentCount: 1, pAttachments: &view, width: extent.Width, height: extent.Height, layers: 1);
        Check(vk.CreateFramebuffer(device, &info, null, out var result), "framebuffer");
        releases.Push(() => vk.DestroyFramebuffer(device, result, null));
        return result;
    }
}
