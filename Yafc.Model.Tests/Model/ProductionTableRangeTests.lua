-- A waste-consumer sheet for the range analysis: make-a makes a and the by-product waste, make-b makes b from waste, and make-b-alt
-- makes b from nothing. When the chest of b is full and the chest of a requests, nothing consumes the waste.
data = {
  raw = {
    item = {
      a = {
        type = "item",
        name = "a",
      },
      b = {
        type = "item",
        name = "b",
      },
      waste = {
        type = "item",
        name = "waste",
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
          { type = "item", name = "waste", amount = 1 },
        },
      },
      ["make-b"] = {
        type = "recipe",
        name = "make-b",
        ingredients = {
          { type = "item", name = "waste", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "b", amount = 1 },
        },
      },
      ["make-b-alt"] = {
        type = "recipe",
        name = "make-b-alt",
        ingredients = {},
        energy_required = 1,
        results = {
          { type = "item", name = "b", amount = 1 },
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
    planet = 0
  },
}
