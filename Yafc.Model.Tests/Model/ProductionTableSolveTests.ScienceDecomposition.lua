data = {
  raw = {
    item = {
      ore = {
        type = "item",
        name = "ore",
      },
      pack = {
        type = "item",
        name = "pack",
      },
    },
    ["assembling-machine"] = {
      ["assembling-machine-e1"] = {
        type = "assembling-machine",
        name = "assembling-machine-e1",
        crafting_speed = 1,
        energy_source = {
          type = "electric",
        },
        energy_usage = "100kW",
        crafting_categories = { "crafting" },
        allowed_effects = {
          "consumption",
          "speed",
          "pollution",
          "productivity",
        },
      },
    },
    lab = {
      lab = {
        type = "lab",
        name = "lab",
        inputs = { "pack" },
        energy_source = { type = "void" },
        energy_usage = "1kW",
        selection_box = { { -1.5, -1.5 }, { 1.5, 1.5 } },
      },
    },
    technology = {
      research = {
        type = "technology",
        name = "research",
        unit = { count = 1, time = 1, ingredients = { { "pack", 1 } } },
      },
    },
    planet = {
      nauvis = {
        name = "nauvis",
        type = "planet",
      },
    },
    recipe = {
      ["make-pack"] = {
        type = "recipe",
        name = "make-pack",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "pack", amount = 1 },
        },
      },
      ["use-pack"] = {
        type = "recipe",
        name = "use-pack",
        ingredients = {
          { type = "item", name = "pack", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "ore", amount = 1 },
        },
      },
    },
    quality = {
      normal = {
        name = "normal",
        type = "quality",
        level = 0,
      },
      uncommon = {
        name = "uncommon",
        type = "quality",
        level = 1,
      },
    },
  },
}
defines.prototypes = {
  entity = {
    ["assembling-machine"] = 0,
    lab = 0,
  },
  item = {
    item = 0,
  },
  ["space-location"] = {
    planet = 0,
  },
}
