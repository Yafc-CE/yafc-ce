-- A sheet with an implicit link: research consumes the normal pack, and make-pack (of uncommon quality) makes the uncommon pack from plates,
-- which each build of the sheet links again with an implicit link. make-a makes a, the desired product.
data = {
  raw = {
    item = {
      a = {
        type = "item",
        name = "a",
      },
      pack = {
        type = "item",
        name = "pack",
      },
      plate = {
        type = "item",
        name = "plate",
      },
    },
    ["assembling-machine"] = {
      ["assembling-machine"] = {
        type = "assembling-machine",
        name = "assembling-machine",
        crafting_speed = 1,
        energy_source = {
          type = "void",
        },
        energy_usage = "100kW",
        crafting_categories = { "crafting" },
      },
    },
    lab = {
      lab = {
        type = "lab",
        name = "lab",
        inputs = { "pack" },
        energy_source = { type = "void" },
        energy_usage = "1kW",
      },
    },
    planet = {
      nauvis = {
        name = "nauvis",
        type = "planet",
      },
    },
    recipe = {
      ["make-a"] = {
        type = "recipe",
        name = "make-a",
        ingredients = {},
        energy_required = 1,
        results = {
          { type = "item", name = "a", amount = 1 },
        },
      },
      ["make-pack"] = {
        type = "recipe",
        name = "make-pack",
        -- A recipe without solid ingredients has no quality.
        ingredients = {
          { type = "item", name = "plate", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "pack", amount = 1 },
        },
      },
    },
    technology = {
      research = {
        type = "technology",
        name = "research",
        unit = { count = 1, time = 1, ingredients = { { "pack", 1 } } },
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
    planet = 0
  },
}
