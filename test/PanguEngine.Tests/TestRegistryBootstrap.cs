using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Client.UI.Huds;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Registries;
using PanguEngine.Server.Commands;
using PanguEngine.Tests.Network;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Entities;
using PanguEngine.World.Items;

namespace PanguEngine.Tests;

internal static class TestRegistryBootstrap
{
    internal static readonly object CustomIdValue = new();
    internal static readonly Item NonPlaceableItem = new();
    internal static readonly SoundEvent ItemUseSound = new(BuiltinSoundCategories.SoundEffects);
    internal static readonly MessageCategory CustomMessageCategory = new("Custom");

    internal static readonly Block StatefulBlock = new(
        BlockProperty.CreateBoolean("powered"), BlockProperty.CreateInteger("level", 0, 2));

    internal static readonly Block PaletteBlock = new(BlockProperty.CreateInteger("variant", 0, 511));

    internal static RegistryManager Manager { get; private set; } = null!;

    internal static RegistryIdTable<object> CustomIdTable { get; private set; } = null!;

    [ModuleInitializer]
    internal static void Initialize()
    {
        if (AssemblyLoadContext.GetLoadContext(typeof(TestRegistryBootstrap).Assembly) != AssemblyLoadContext.Default)
            return;

        Manager = new RegistryManager();
        BuiltinRegistries.Register(Manager);
        BuiltinIdTables.Register(Manager);
        BuiltinPackets.Register(BuiltinRegistries.ServerboundPacket, BuiltinRegistries.ClientboundPacket);
        TestPlayPackets.Register(Manager);
        var custom = new Registry<object>(ResourceKey.Parse("test:server_ids"));
        custom.Register(ResourceKey.Parse("test:value"), CustomIdValue);
        CustomIdTable = new RegistryIdTable<object>(custom);
        Manager.Register(custom);
        Manager.RegisterIdTable(CustomIdTable);
        BuiltinHuds.Register(BuiltinRegistries.Hud);
        BuiltinBlocks.Register(BuiltinRegistries.Block);
        BuiltinItems.Register(BuiltinRegistries.Item);
        BuiltinRegistries.Item.Register(ResourceKey.Parse("test:stateful_block"), new BlockItem(StatefulBlock));
        BuiltinRegistries.Item.Register(ResourceKey.Parse("test:non_placeable"), NonPlaceableItem);
        BuiltinRegistries.Block.Register(ResourceKey.Parse("test:stateful_block"), StatefulBlock);
        BuiltinRegistries.Block.Register(ResourceKey.Parse("test:palette_block"), PaletteBlock);
        BuiltinSoundCategories.Register(BuiltinRegistries.SoundCategory);
        BuiltinSoundEvents.Register(BuiltinRegistries.SoundEvent);
        BuiltinMessageCategories.Register(BuiltinRegistries.MessageCategory);
        BuiltinCommands.Register(BuiltinRegistries.Command);
        BuiltinRegistries.MessageCategory.Register(ResourceKey.Parse("test:custom_message"), CustomMessageCategory);
        BuiltinRegistries.SoundEvent.Register(ResourceKey.Parse("test:item_use"), ItemUseSound);
        BuiltinInputActions.Register(BuiltinRegistries.InputAction);
        BuiltinInputContexts.Register(BuiltinRegistries.InputContext);
        BuiltinEntityTypes.Register(BuiltinRegistries.EntityType);
        BuiltinRegistries.EntityType.Register(ResourceKey.Parse("test:probe"), EntityManagerTests.ProbeType);
        BuiltinRegistries.EntityType.Register(ResourceKey.Parse("test:empty"), TestEntities.EmptyType);
        BuiltinRegistries.EntityType.Register(ResourceKey.Parse("test:wide"), TestEntities.WideType);
        Manager.FreezeAll();
        BuiltinIdTables.ServerboundPacket.Allocate();
        BuiltinIdTables.ClientboundPacket.Allocate();
        BuiltinIdTables.Block.Allocate();
        BlockStateIds.Build();
        BuiltinIdTables.Item.Allocate();
        BuiltinIdTables.EntityType.Allocate();
        BuiltinIdTables.SoundEvent.Allocate();
        BuiltinIdTables.MessageCategory.Allocate();
        typeof(Engine).GetProperty(nameof(Engine.RegistryManager))!.SetValue(null, Manager);
    }
}