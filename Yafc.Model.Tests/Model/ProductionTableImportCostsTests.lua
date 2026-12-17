data = {
  raw = {
    item = {
      ["ore-a"] = {
        type = "item",
        name = "ore-a",
      },
      ["ore-b"] = {
        type = "item",
        name = "ore-b",
      },
      catalyst = {
        type = "item",
        name = "catalyst",
      },
      plate = {
        type = "item",
        name = "plate",
      },
      coal = {
        type = "item",
        name = "coal",
        fuel_category = "chemical",
        fuel_value = "1MJ",
      },
    },
    ["assembling-machine"] = {
      assembler = {
        type = "assembling-machine",
        name = "assembler",
        crafting_speed = 1,
        energy_source = {
          type = "void",
        },
        energy_usage = "100kW",
        crafting_categories = { "crafting" },
      },
      ["burner-assembler"] = {
        type = "assembling-machine",
        name = "burner-assembler",
        crafting_speed = 1,
        energy_source = {
          type = "burner",
          fuel_categories = { "chemical" },
        },
        energy_usage = "3MW",
        crafting_categories = { "coal-making" },
      },
    },
    planet = {
      nauvis = {
        name = "nauvis",
        type = "planet",
      },
    },
    recipe = {
      ["plate-from-a"] = {
        type = "recipe",
        name = "plate-from-a",
        ingredients = {
          { type = "item", name = "ore-a", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "plate", amount = 1 },
        },
      },
      ["plate-from-b"] = {
        type = "recipe",
        name = "plate-from-b",
        ingredients = {
          { type = "item", name = "ore-b", amount = 1 },
          { type = "item", name = "catalyst", amount = 10 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "plate", amount = 1 },
          { type = "item", name = "catalyst", amount = 9 },
        },
      },
      ["coal-from-ore-a"] = {
        type = "recipe",
        name = "coal-from-ore-a",
        category = "coal-making",
        ingredients = {
          { type = "item", name = "ore-a", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "coal", amount = 2 },
        },
      },
    },
    quality = {
      normal = {
        name = "normal",
        type = "quality",
        level = 0,
      },
    },
  },
}
defines.prototypes = {
  entity = {
    ["assembling-machine"] = 0,
  },
  item = {
    item = 0,
  },
  ["space-location"] = {
    planet = 0,
  },
}
