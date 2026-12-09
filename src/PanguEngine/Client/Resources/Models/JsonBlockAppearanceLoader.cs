using System.Text.Json;
using System.Text.Json.Serialization;
using PanguEngine.Registries;
using PanguEngine.Resources;
using PanguEngine.World.Blocks;

namespace PanguEngine.Client.Resources.Models;

internal sealed class JsonBlockAppearanceLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly ResourceManager _resources;

    internal JsonBlockAppearanceLoader(ResourceManager resources)
    {
        _resources = resources;
    }

    internal UnresolvedBlockAppearance Load(ResourceKey appearanceKey)
    {
        var resourceKey = ResourceKey.Create(
            appearanceKey.Namespace,
            $"appearances/{appearanceKey.Path}.json");
        JsonBlockAppearance definition;
        try
        {
            definition = JsonSerializer.Deserialize<JsonBlockAppearance>(
                             _resources.ReadAllText(resourceKey), JsonOptions)
                         ?? throw new InvalidDataException(
                             $"Block appearance '{appearanceKey}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Failed to parse block appearance '{appearanceKey}'.", exception);
        }

        var renderType = ParseRenderType(definition.RenderType, appearanceKey);

        if (definition.Parent is not null && definition.Parent.Length == 0)
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' parent reference must be a non-empty string.");

        var variants = definition.Variants.ValueKind switch
        {
            JsonValueKind.Undefined => null,
            JsonValueKind.Object => ParseVariants(definition.Variants, appearanceKey),
            JsonValueKind.Null => throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variants cannot be null."),
            _ => throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variants must be an object.")
        };

        return new UnresolvedBlockAppearance(
            appearanceKey,
            definition.Parent,
            ParseModels(definition.Models, appearanceKey),
            variants,
            renderType);
    }

    private static BlockRenderType? ParseRenderType(JsonElement value, ResourceKey appearanceKey)
    {
        if (value.ValueKind == JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            switch (value.GetString())
            {
                case "opaque": return BlockRenderType.Opaque;
                case "translucent": return BlockRenderType.Translucent;
            }
        }

        throw new InvalidOperationException(
            $"Block appearance '{appearanceKey}' render_type must be 'opaque' or 'translucent'.");
    }

    internal IReadOnlyDictionary<BlockState, IReadOnlyList<UnresolvedBlockAppearanceEntry>>
        ExpandVariants(
            ResourceKey blockKey,
            Block block,
            ResourceKey sourceKey,
            IReadOnlyDictionary<
                string,
                IReadOnlyList<UnresolvedBlockAppearanceEntry>> variantDefinitions)
    {
        var stateDefinition = block.StateDefinition;
        var exactVariants = new Dictionary<
            BlockState,
            IReadOnlyList<UnresolvedBlockAppearanceEntry>>();
        var variantSources = new Dictionary<BlockState, string>();
        IReadOnlyList<UnresolvedBlockAppearanceEntry>? fallback = null;
        foreach (var variant in variantDefinitions)
        {
            if (variant.Key.Length == 0)
            {
                fallback = variant.Value;
                continue;
            }

            var conditions = ParseStateConditions(
                stateDefinition,
                sourceKey,
                blockKey,
                variant.Key);
            for (var stateIndex = 0; stateIndex < stateDefinition.States.Count; stateIndex++)
            {
                if (!MatchesState(stateDefinition, stateIndex, conditions))
                    continue;

                var state = stateDefinition.States[stateIndex];
                if (!exactVariants.TryAdd(state, variant.Value))
                {
                    throw new InvalidDataException(
                        $"Block appearance '{sourceKey}' variant key '{variant.Key}' for block '{blockKey}' overlaps variant key '{variantSources[state]}' at state '{GetStateKey(stateDefinition, stateIndex)}'.");
                }

                variantSources.Add(state, variant.Key);
            }
        }

        var expandedVariants = new Dictionary<
            BlockState,
            IReadOnlyList<UnresolvedBlockAppearanceEntry>>();
        var states = stateDefinition.States;
        for (var stateIndex = 0; stateIndex < states.Count; stateIndex++)
        {
            var state = states[stateIndex];
            if (exactVariants.TryGetValue(state, out var candidates))
            {
                expandedVariants.Add(state, candidates);
                continue;
            }

            if (fallback is null)
                throw new InvalidDataException(
                    $"Block appearance '{sourceKey}' for block '{blockKey}' does not cover state '{GetStateKey(stateDefinition, stateIndex)}'.");
            expandedVariants.Add(state, fallback);
        }

        return expandedVariants;
    }

    private static IReadOnlyDictionary<
        string,
        IReadOnlyList<UnresolvedBlockAppearanceEntry>> ParseVariants(
        JsonElement value,
        ResourceKey appearanceKey)
    {
        var variants = new Dictionary<
            string,
            IReadOnlyList<UnresolvedBlockAppearanceEntry>>(StringComparer.Ordinal);
        var variantKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variant in value.EnumerateObject())
        {
            if (!variantKeys.Add(variant.Name))
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' contains duplicate variant key '{variant.Name}'.");
            variants.Add(
                variant.Name,
                ParseEntries(variant.Value, appearanceKey, variant.Name));
        }

        if (variants.Count == 0)
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variants must contain at least one entry.");

        return variants;
    }

    private static Dictionary<string, BlockModelValue> ParseModels(
        Dictionary<string, string?>? values,
        ResourceKey appearanceKey)
    {
        var models = new Dictionary<string, BlockModelValue>(StringComparer.Ordinal);
        if (values is null)
            return models;

        foreach (var (name, value) in values)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(value))
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' contains an empty model alias entry.");
            models.Add(name, ParseModelValue(value, appearanceKey));
        }

        return models;
    }

    private static (int PropertyIndex, int ValueIndex)[] ParseStateConditions(
        BlockStateDefinition definition,
        ResourceKey appearanceKey,
        ResourceKey blockKey,
        string variantKey)
    {
        var parts = variantKey.Split(',');
        var conditions = new (int PropertyIndex, int ValueIndex)[parts.Length];
        var propertyIndexes = new HashSet<int>();
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            var separatorIndex = part.IndexOf('=');
            if (separatorIndex <= 0 ||
                separatorIndex != part.LastIndexOf('=') ||
                separatorIndex == part.Length - 1)
            {
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant key '{variantKey}' for block '{blockKey}' contains invalid condition '{part}'.");
            }

            var propertyName = part[..separatorIndex];
            var value = part[(separatorIndex + 1)..];
            var propertyIndex = definition.GetPropertyIndex(propertyName);
            if (propertyIndex < 0)
            {
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant key '{variantKey}' for block '{blockKey}' contains unknown property '{propertyName}'.");
            }

            if (!propertyIndexes.Add(propertyIndex))
            {
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant key '{variantKey}' for block '{blockKey}' repeats property '{propertyName}'.");
            }

            var property = definition.Properties[propertyIndex];
            var valueIndex = property.GetValueIndex(value);
            if (valueIndex < 0)
            {
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant key '{variantKey}' for block '{blockKey}' contains unknown value '{value}' for property '{propertyName}'.");
            }

            conditions[index] = (propertyIndex, valueIndex);
        }

        return conditions;
    }

    private static bool MatchesState(
        BlockStateDefinition definition,
        int stateIndex,
        IReadOnlyList<(int PropertyIndex, int ValueIndex)> conditions)
    {
        foreach (var condition in conditions)
        {
            var property = definition.Properties[condition.PropertyIndex];
            var valueIndex = stateIndex / definition.Strides[condition.PropertyIndex] % property.ValueCount;
            if (valueIndex != condition.ValueIndex)
                return false;
        }

        return true;
    }

    private static string GetStateKey(BlockStateDefinition definition, int stateIndex)
    {
        var properties = new string[definition.Properties.Count];
        for (var propertyIndex = 0; propertyIndex < definition.Properties.Count; propertyIndex++)
        {
            var property = definition.Properties[propertyIndex];
            var valueIndex = stateIndex / definition.Strides[propertyIndex] % property.ValueCount;
            properties[propertyIndex] = $"{property.Name}={property.GetValueString(valueIndex)}";
        }

        return string.Join(",", properties);
    }

    private static List<UnresolvedBlockAppearanceEntry> ParseEntries(
        JsonElement value,
        ResourceKey appearanceKey,
        string variantKey)
    {
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variant '{variantKey}' must be a model object or an array.");

        JsonElement[] entries = value.ValueKind == JsonValueKind.Object
            ? [value]
            : value.EnumerateArray().ToArray();

        if (entries.Length == 0)
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variant '{variantKey}' must contain at least one model.");

        var result = new List<UnresolvedBlockAppearanceEntry>(entries.Length);
        long totalWeight = 0;
        for (var index = 0; index < entries.Length; index++)
        {
            JsonBlockAppearanceEntry entry;
            try
            {
                entry = JsonSerializer.Deserialize<JsonBlockAppearanceEntry>(
                            entries[index].GetRawText(), JsonOptions)
                        ?? throw new InvalidDataException(
                            $"Block appearance '{appearanceKey}' variant '{variantKey}' model {index} is null.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Failed to parse block appearance '{appearanceKey}' variant '{variantKey}' model {index} at JSON path '{exception.Path}'.",
                    exception);
            }

            var modelValue = ParseModel(entry.Model, appearanceKey, variantKey, index);
            var weight = entry.Weight;
            if (weight <= 0)
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant '{variantKey}' model {index} weight must be positive.");
            totalWeight += weight;
            if (totalWeight > int.MaxValue)
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' variant '{variantKey}' total weight exceeds Int32.MaxValue.");

            result.Add(new UnresolvedBlockAppearanceEntry(
                ParseModelValue(modelValue, appearanceKey),
                weight,
                ParseRotation(entry.Rotation, appearanceKey, variantKey, index)));
        }

        return result;
    }

    private static string ParseModel(
        string? value,
        ResourceKey appearanceKey,
        string variantKey,
        int index)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variant '{variantKey}' model {index} reference must be a non-empty string.");
        }

        return value;
    }

    private static BlockModelValue ParseModelValue(
        string value,
        ResourceKey appearanceKey)
    {
        if (value.StartsWith('#'))
        {
            var name = value[1..];
            if (name.Length == 0)
                throw new InvalidDataException(
                    $"Block appearance '{appearanceKey}' contains an empty model alias reference.");
            return new BlockModelValue.Variable(name);
        }

        var key = value.Contains(':')
            ? ResourceKey.Parse(value)
            : ResourceKey.Create(appearanceKey.Namespace, value);
        return new BlockModelValue.Resource(key);
    }

    private static BlockModelRotation ParseRotation(
        JsonBlockAppearanceRotation value,
        ResourceKey appearanceKey,
        string variantKey,
        int index)
    {
        return new BlockModelRotation(
            ParseAngle(value.X, appearanceKey, variantKey, index, "x"),
            ParseAngle(value.Y, appearanceKey, variantKey, index, "y"),
            ParseAngle(value.Z, appearanceKey, variantKey, index, "z"));
    }

    private static int ParseAngle(
        int value,
        ResourceKey appearanceKey,
        string variantKey,
        int index,
        string axis)
    {
        if (value is not (0 or 90 or 180 or 270))
            throw new InvalidDataException(
                $"Block appearance '{appearanceKey}' variant '{variantKey}' model {index} rotation.{axis} must be 0, 90, 180, or 270.");
        return value;
    }
}