-- Two temperatures of steam. The first one that is loaded cannot be produced, because nothing unlocks its recipe.
local function steam_recipe(name, temperature, enabled)
  return {
    type = "recipe",
    name = name,
    enabled = enabled,
    ingredients = {},
    results = { { type = "fluid", name = "steam", amount = 10, temperature = temperature } },
  }
end

data = {
  raw = {
    planet = {
      nauvis = {
        name = "nauvis",
        type = "planet",
        map_gen_settings = {
          autoplace_settings = {
            entity = {
              settings = {
                -- Placing the assembler on the map makes it accessible without an item.
                ["test-assembler"] = {},
              },
            },
          },
        },
      },
    },
    fluid = {
      steam = {
        type = "fluid",
        name = "steam",
        default_temperature = 15,
        max_temperature = 1000,
        heat_capacity = "0.2kJ",
        icon = "",
      },
    },
    -- An array, to load the recipes in this order.
    recipe = {
      steam_recipe("unreachable-steam", 500, false),
      steam_recipe("reachable-steam", 165, true),
    },
    technology = {
      ["steam-trigger"] = {
        type = "technology",
        name = "steam-trigger",
        research_trigger = { type = "craft-fluid", fluid = "steam", amount = 500 },
      },
    },
    ["assembling-machine"] = {
      ["test-assembler"] = {
        type = "assembling-machine",
        name = "test-assembler",
        energy_source = { type = "void" },
        energy_usage = "1kW",
        crafting_speed = 1,
        crafting_categories = { "crafting" },
      },
    },
  },
}

defines.prototypes = {
  entity = {
    ["assembling-machine"] = 0,
  },
  item = {},
  fluid = {
    fluid = 0,
  },
  ["space-location"] = {
    planet = 0,
  },
}
