-- Settings that make no sense are found, and the fix buttons mend them. All tests share the settings, so each of these works on a copy and puts
-- the settings, what was worked out from them and the file back in the same tick. No waits in this file.

local function has(text, piece) return string.find(text or "", piece, 1, true) ~= nil end

local function join(list)
  local all = {}
  for i = 0, (list and get(list, "Count") or 0) - 1 do all[#all + 1] = tostring(get(list, "[" .. i .. "]")) end
  return table.concat(all, ", ")
end

-- Runs a test on a copy of the settings. Its checks are kept and made only when everything is back: a broken one must not leave the copy in use.
-- (pcall catches Lua's own errors only; DoctorFixes.Run catches its own in C# and answers that it failed.)
local function borrow(body)
  local food, fixes, json = class("EmbalmedEats.Core.Preservation"), class("EmbalmedEats.Doctor.DoctorFixes"), class("Newtonsoft.Json.JsonConvert")
  local files, paths = class("System.IO.File"), class("System.IO.Path")
  local saved = food.Config
  local was = call(json, "SerializeObject", saved)
  local copy = class("EmbalmedEats.Config.EmbalmedEatsConfig").__new()
  call(json, "PopulateObject", was, copy)
  local file = call(paths, "Combine", get(class("Vintagestory.API.Config.GamePaths"), "ModConfig"), get(class("EmbalmedEats.EmbalmedEatsModSystem"), "ConfigFile"))
  local there = call(files, "Exists", file)
  local content = there and call(files, "ReadAllBytes", file)
  local folder = call(paths, "Combine", call(paths, "GetTempPath"), "embalmedeats-selftest")

  local found = {}
  local function expect(say, ok, now) found[#found + 1] = { say, ok, now } end
  -- Changes settings as their file writes them, a list by a whole new one
  local function change(text)
    call(json, "PopulateObject", text, food.Config)
    food.ClearCache()
  end

  -- The fixes keep the old settings file: in a temporary folder, not in the server's ModData
  set(fixes, "BackupFolderOverride", folder)
  set(food, "Config", copy)
  food.ClearCache()
  local fine, why = pcall(body, expect, change, food)
  set(food, "Config", saved)
  food.ClearCache()
  set(fixes, "BackupFolderOverride", nil)
  if there then call(files, "WriteAllBytes", file, content) elseif call(files, "Exists", file) then call(files, "Delete", file) end

  for _, one in ipairs(found) do check(one[1], one[2], one[3]) end
  check("no error on the way", fine, tostring(why))
  check("the settings are as they were", food.Config == saved and call(json, "SerializeObject", food.Config) == was, call(json, "SerializeObject", food.Config))
end

test("doctor settings: what makes no sense is found", function()
  borrow(function(expect, change)
    change([[{
      "ToxicityDecayPerGameHour": 0,
      "MaxToxicity": 2,
      "WaxItems": ["game:nosuchwax"],
      "AlwaysPreservable": ["game:nosuchfood-*", "nosuchmod:thing"],
      "FallbackDisplayScale": 10,
      "ToxicityStages": [
        { "Threshold": 1, "Name": "queasy", "SatietyLossPercent": 30 },
        { "Threshold": 1, "Name": "nosuchstage", "SatietyLossPercent": 50 }
      ]
    }]])
    local list, by_key, keys, raw = call(class("EmbalmedEats.Doctor.ModChecks"), "Server", c.Sapi, "en", nil), {}, {}, {}
    for i = 0, get(list, "Count") - 1 do
      local one = get(list, "[" .. i .. "]")
      by_key[one.Key] = by_key[one.Key] or one
      keys[#keys + 1] = one.Key
      local text = (one.Title or "") .. join(one.Details) .. (one.Advice or "") .. (one.FixLabel or "")
      if has(text, "embalmedeats:doctor-") then raw[#raw + 1] = text end
    end
    local all = table.concat(keys, ", ")
    for _, key in ipairs({ "cfg-ToxicityDecayPerGameHour", "method-wax", "cfg-lists", "cfg-FallbackDisplayScale", "cfg-ToxicityStages", "cfg-stage-names" }) do
      expect("found: " .. key, by_key[key] ~= nil, all)
    end
    local lists = by_key["cfg-lists"] and join(by_key["cfg-lists"].Details) or ""
    expect("the food lists' typo is named", has(lists, "game:nosuchfood-*"), lists)
    expect("the food lists' entry of a mod that isn't installed is no typo", by_key["cfg-lists"] ~= nil and not has(lists, "nosuchmod:thing"), lists)
    local fix = by_key["method-wax"] and by_key["method-wax"].Fix
    expect("the default is offered for WaxItems", fix == "embalmedeats:default", show(fix))
    -- The stages are at 1 only, so 2 reaches them all
    expect("MaxToxicity is fine when every stage can be reached", by_key["cfg-MaxToxicity"] == nil, all)
    expect("every finding has all its texts", #raw == 0, table.concat(raw, " / "))
  end)
end)

-- A fix, and what it said.
local function run(name, argument)
  local answer = call(class("EmbalmedEats.Doctor.DoctorFixes"), "Run", c.Sapi, name, argument, "en")
  return get(answer, "Item1") or "", get(answer, "Item2")
end

test("doctor fixes: a setting goes back to its default, and the old file is kept", function()
  borrow(function(expect, change, food)
    change('{ "ToxicityDecayPerGameHour": 0 }')
    local default = class("EmbalmedEats.Config.EmbalmedEatsConfig").__new().ToxicityDecayPerGameHour
    local said, failed = run("embalmedeats:default", "toxicitydecaypergamehour")
    local now = food.Config.ToxicityDecayPerGameHour
    expect("the fix works", not failed, said)
    expect("the default isn't what it was set to", default > 0.0001, default)
    expect("the setting is the default again", math.abs(now - default) <= 0.0001, now .. ", default " .. default)
    expect("it says where the old file is kept", has(said, "embalmedeats-selftest"), said)
    expect("it has all its texts", not has(said, "embalmedeats:doctor-"), said)
  end)
end)

test("doctor fixes: mistyped entries are dropped from the food lists", function()
  borrow(function(expect, change, food)
    change('{ "AlwaysPreservable": ["game:nosuchfood-*", "nosuchmod:thing", "game:redmeat-*"] }')
    local said, failed = run("drop-unmatched", "")
    local left = join(food.Config.AlwaysPreservable)
    expect("the fix works", not failed, said)
    expect("only the typo is gone", left == "nosuchmod:thing, game:redmeat-*", left)
    expect("it has all its texts", not has(said, "embalmedeats:doctor-"), said)
  end)
end)

test("doctor fixes: the methods are switched on", function()
  borrow(function(expect, change, food)
    change('{ "EnableWaxDipping": false }')
    local said, failed = run("methods-on", "")
    expect("the fix works", not failed, said)
    expect("wax dipping is on", food.Config.EnableWaxDipping == true, show(food.Config.EnableWaxDipping))
    expect("it has all its texts", not has(said, "embalmedeats:doctor-"), said)
  end)
end)

test("doctor fixes: curing all works, and what there isn't is refused", function()
  borrow(function(expect)
    local said, failed = run("cure", "all")
    expect("curing all works", not failed, said)
    expect("curing has all its texts", not has(said, "embalmedeats:doctor-"), said)
    said, failed = run("default", "NoSuchSetting")
    expect("a setting there isn't is refused", failed == true, said)
    said, failed = run("embalmedeats:nosuchfix", "")
    expect("a fix there isn't is refused", failed == true, said)
  end)
end)

test("doctor fixes: a fix through the doctor's event", function()
  borrow(function(expect, change, food)
    change('{ "ToxicityPerItem": 0 }')
    local default = class("EmbalmedEats.Config.EmbalmedEatsConfig").__new().ToxicityPerItem
    local tree = class("Vintagestory.API.Datastructures.TreeAttribute").__new()
    for name, text in pairs({ id = "embalmedeats:default", argument = "ToxicityPerItem", side = "server", language = "en" }) do tree:SetString(name, text) end
    call(c.Sapi, "Event.PushEvent", get(class("EmbalmedEats.Doctor.DoctorBridge"), "FixEvent"), tree)
    local said, now = call(tree, "GetString", "result") or "", food.Config.ToxicityPerItem
    expect("it doesn't say it failed", not call(tree, "GetBool", "failed"), said)
    expect("it says what it did", said ~= "", "nothing")
    expect("the default isn't what it was set to", default ~= 0, default)
    expect("the setting is the default again", now == default, now .. ", default " .. default)
    expect("it has all its texts", not has(said, "embalmedeats:doctor-"), said)
  end)
end)
