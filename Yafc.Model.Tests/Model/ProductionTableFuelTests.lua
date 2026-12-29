data = {
  raw = {
    item = {
      wood = {
        type = "item",
        name = "wood",
        fuel_category = "chemical",
        fuel_value = "2MJ",
        burnt_result = "ash"
      },
      coal = {
        type = "item",
        name = "coal",
        fuel_category = "chemical",
        fuel_value = "4MJ",
        burnt_result = "ash"
      },
      canister = {
        type = "item",
        name = "canister",
        fuel_category = "chemical",
        fuel_value = "10MJ",
        burnt_result = "empty-canister"
      },
      ["empty-canister"] = {
        type = "item",
        name = "empty-canister",
      },
      fuel = {
        type = "item",
        name = "fuel",
        fuel_category = "chemical",
        fuel_value = "15MJ",
      },
      ash = {
        type = "item",
        name = "ash",
      },
      ore = {
        type = "item",
        name = "ore",
      },
      plate = {
        type = "item",
        name = "plate",
      },
      gear = {
        type = "item",
        name = "gear",
      },
    },
    fluid = {
      gas = {
        type = "fluid",
        name = "gas",
        fuel_value = "1kJ",
      },
      oil = {
        type = "fluid",
        name = "oil",
        fuel_value = "1kJ",
      },
      steam = {
        type = "fluid",
        name = "steam",
        default_temperature = 15,
        max_temperature = 1000,
        heat_capacity = "0.2kJ",
      },
    },
    ["assembling-machine"] = {
      ["assembling-machine-f1"] = {
        type = "assembling-machine",
        name = "assembling-machine-f1",
        crafting_speed = 0.5,
        energy_source = {
          type = "burner",
          fuel_categories = { "chemical" },
          burnt_inventory_size = 1,
        },
        energy_usage = "75kW",
        crafting_categories = { "crafting" },
      },
      ["assembling-machine-f0"] = {
        type = "assembling-machine",
        name = "assembling-machine-f0",
        crafting_speed = 0.5,
        energy_source = {
          type = "burner",
          fuel_categories = { "chemical" },
        },
        energy_usage = "75kW",
        crafting_categories = { "crafting" },
      },
      ["assembling-machine-g1"] = {
        type = "assembling-machine",
        name = "assembling-machine-g1",
        crafting_speed = 0.5,
        energy_source = {
          type = "fluid",
          burns_fluid = true,
          fluid_box = { volume = 100 },
        },
        energy_usage = "75kW",
        crafting_categories = { "crafting" },
      },
      ["assembling-machine-e1"] = {
        type = "assembling-machine",
        name = "assembling-machine-e1",
        crafting_speed = 0.75,
        energy_source = {
          type = "electric",
        },
        energy_usage = "150kW",
        crafting_categories = { "crafting" },
      },
      ["assembling-machine-h1"] = {
        type = "assembling-machine",
        name = "assembling-machine-h1",
        crafting_speed = 0.5,
        energy_source = {
          type = "fluid",
          fluid_box = {
            filter = "steam",
            minimum_temperature = 600,
          },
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
      smelt = {
        type = "recipe",
        name = "smelt",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 5,
        results = {
          { type = "item", name = "plate", amount = 1 },
        },
      },
      ["smelt-with-ash"] = {
        type = "recipe",
        name = "smelt-with-ash",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 5,
        results = {
          { type = "item", name = "plate", amount = 1 },
          { type = "item", name = "ash", amount = 1 },
        },
      },
      ["dig-coal"] = {
        type = "recipe",
        name = "dig-coal",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 100,
        results = {
          { type = "item", name = "coal", amount = 1 },
        },
      },
      ["make-gear"] = {
        type = "recipe",
        name = "make-gear",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "item", name = "gear", amount = 1 },
        },
      },
      ["heat-steam"] = {
        type = "recipe",
        name = "heat-steam",
        ingredients = {
          { type = "item", name = "ore", amount = 1 },
        },
        energy_required = 1,
        results = {
          { type = "fluid", name = "steam", amount = 10, temperature = 500 },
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
  },
  item = {
    item = 0,
  },
  fluid = {
    fluid = 0,
  },
  ["space-location"] = {
    planet = 0
  },
}
