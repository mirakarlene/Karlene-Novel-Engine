// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using Silk.NET.Vulkan;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    private DescriptorSetLayout setLayout;
    private DescriptorPool descriptors;
    private PipelineLayout layout;
    private Sampler sampler;
    private readonly record struct Resident(DescriptorSet Descriptor, SkiaSharp.GRVkImageInfo Info, int Width, int Height);
    private Dictionary<Asset, Resident> textures = new();
    private const ShaderStageFlags Stages = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;

    private void Layout(uint count)
    {
        var binding = new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.FragmentBit);
        var setInfo = new DescriptorSetLayoutCreateInfo(StructureType.DescriptorSetLayoutCreateInfo,
            bindingCount: 1, pBindings: &binding);
        Check(vk.CreateDescriptorSetLayout(device, &setInfo, null, out setLayout), "texture layout");
        releases.Push(() => vk.DestroyDescriptorSetLayout(device, setLayout, null));
        var range = new PushConstantRange(Stages, 0, (uint)sizeof(QuadParams));
        var set = setLayout;
        var info = new PipelineLayoutCreateInfo(StructureType.PipelineLayoutCreateInfo, setLayoutCount: 1, pSetLayouts: &set,
            pushConstantRangeCount: 1, pPushConstantRanges: &range);
        Check(vk.CreatePipelineLayout(device, &info, null, out layout), "layout");
        releases.Push(() => vk.DestroyPipelineLayout(device, layout, null));

        var size = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, count);
        var poolInfo = new DescriptorPoolCreateInfo(StructureType.DescriptorPoolCreateInfo, flags: DescriptorPoolCreateFlags.FreeDescriptorSetBit, maxSets: count,
            poolSizeCount: 1, pPoolSizes: &size);
        Check(vk.CreateDescriptorPool(device, &poolInfo, null, out descriptors), "descriptors");
        releases.Push(() => vk.DestroyDescriptorPool(device, descriptors, null));
        const SamplerAddressMode clamp = SamplerAddressMode.ClampToEdge;
        var sampleInfo = new SamplerCreateInfo(StructureType.SamplerCreateInfo, magFilter: Silk.NET.Vulkan.Filter.Linear,
            minFilter: Silk.NET.Vulkan.Filter.Linear, addressModeU: clamp, addressModeV: clamp, addressModeW: clamp);
        Check(vk.CreateSampler(device, &sampleInfo, null, out sampler), "sampler");
        releases.Push(() => vk.DestroySampler(device, sampler, null));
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
            releases.Push(() => vk.DestroyShaderModule(device, module, null));
            return module;
        }
    }

    private record struct Pass(RenderPass Render, Pipeline Pipeline);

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
        releases.Push(() => vk.DestroyRenderPass(device, render, null));
        return new(render, default);
    }

    // Framebuffer creation needs the render pass, but the graphics pipeline
    // can be prepared independently before the first acquire.
    private void EnsurePrograms()
    {
        if (scenePass.Pipeline.Handle != 0) return;
        scenePass = Compile(scenePass.Render);
        displayPass = LinearOutput ? Compile(displayPass.Render) : scenePass;
        Sample("pipelines");
    }

    private Pass Compile(RenderPass render)
    {
        var inputs = new PipelineVertexInputStateCreateInfo(StructureType.PipelineVertexInputStateCreateInfo);
        var assembly = new PipelineInputAssemblyStateCreateInfo(StructureType.PipelineInputAssemblyStateCreateInfo,
            topology: PrimitiveTopology.TriangleStrip);
        var viewport = new Viewport(0, 0, extent.Width, extent.Height, 0, 1);
        var view = new PipelineViewportStateCreateInfo(StructureType.PipelineViewportStateCreateInfo,
            viewportCount: 1, pViewports: &viewport, scissorCount: 1);
        var raster = new PipelineRasterizationStateCreateInfo(StructureType.PipelineRasterizationStateCreateInfo, lineWidth: 1);
        var samples = new PipelineMultisampleStateCreateInfo(StructureType.PipelineMultisampleStateCreateInfo,
            rasterizationSamples: SampleCountFlags.Count1Bit);
        // PNGs and solid colors are already premultiplied. Multiplying by
        // source alpha again would darken the sprite and panel edges.
        var blend = new PipelineColorBlendAttachmentState(true, BlendFactor.One, BlendFactor.OneMinusSrcAlpha,
            BlendOp.Add, BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendOp.Add, (ColorComponentFlags)15);
        var blends = new PipelineColorBlendStateCreateInfo(StructureType.PipelineColorBlendStateCreateInfo,
            attachmentCount: 1, pAttachments: &blend);
        var scissor = DynamicState.Scissor;
        var dynamicState = new PipelineDynamicStateCreateInfo(StructureType.PipelineDynamicStateCreateInfo,
            dynamicStateCount: 1, pDynamicStates: &scissor);
        fixed (byte* main = "main\0"u8)
        {
            var shaders = stackalloc PipelineShaderStageCreateInfo[2];
            shaders[0] = new(StructureType.PipelineShaderStageCreateInfo, stage: ShaderStageFlags.VertexBit, module: vertex, pName: main);
            shaders[1] = new(StructureType.PipelineShaderStageCreateInfo, stage: ShaderStageFlags.FragmentBit, module: fragment, pName: main);
            var info = new GraphicsPipelineCreateInfo(StructureType.GraphicsPipelineCreateInfo, stageCount: 2, pStages: shaders,
                pVertexInputState: &inputs, pInputAssemblyState: &assembly, pViewportState: &view, pRasterizationState: &raster,
                pMultisampleState: &samples, pColorBlendState: &blends, pDynamicState: &dynamicState, layout: layout, renderPass: render);
            Check(vk.CreateGraphicsPipelines(device, default, 1, &info, null, out var pipeline), "graphics pipeline");
            releases.Push(() => vk.DestroyPipeline(device, pipeline, null));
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
