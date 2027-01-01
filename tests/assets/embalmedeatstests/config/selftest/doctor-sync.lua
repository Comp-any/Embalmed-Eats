-- The facts a player's game sends along with a question to Vintage Doctor, compared with the server's. The player's game is made up here: the
-- server's own facts, changed.

local function has(text, piece) return string.find(text or "", piece, 1, true) ~= nil end
local facts = "EmbalmedEats.Doctor.ClientFacts"

local function build(put_back) return call(class(facts), "Build", world, "1.0", true, 0, put_back) end
local function text(token) return token and call(token, "ToString") or "" end
local function put(said, name, json) call(said, "set_Item", name, call(class("Newtonsoft.Json.Linq.JToken"), "Parse", json)) end

-- What the server says of a player's facts: the cards in their order, and by key.
local function compare(server, player)
  local some = call(class("EmbalmedEats.Doctor.ModChecks"), "Server", c.Sapi, "en", nil)
  local list = call(some, "GetRange", 0, 0)   -- (an empty list of the kind it fills)
  call(class(facts), "Compare", "en", server, player, list)
  local told = { list = list, count = get(list, "Count"), by_key = {}, missing = {} }
  local said = {}
  for i = 0, told.count - 1 do
    local one = get(list, "[" .. i .. "]")
    local card = { level = tostring(one.Level), title = one.Title or "", at = i }
    told.by_key[one.Key] = told.by_key[one.Key] or card
    said[#said + 1] = one.Key .. "=" .. card.level
    local all = card.title .. (one.Advice or "") .. (one.FixLabel or "")
    for d = 0, get(one, "Details.Count") - 1 do all = all .. get(one, "Details[" .. d .. "]") end
    if has(all, "embalmedeats:doctor-") then told.missing[#told.missing + 1] = all end
  end
  told.cards = #said == 0 and "no cards" or table.concat(said, " / ")
  return told
end
local function check_texts(told) check("the cards have all their texts", #told.missing == 0, table.concat(told.missing, " / ")) end

test("doctor sync: a player's game with the same facts agrees", function()
  local server = build()
  local told = compare(server, call(server, "DeepClone"))
  check("one card, which says they agree", told.count == 1 and told.by_key["sync"] ~= nil and told.by_key["sync"].level == "Ok", told.cards)
  check_texts(told)
end)

test("doctor sync: what differs on a player's game is told", function()
  local server = build()
  local player = call(server, "DeepClone")
  put(player, "creative", '"1:0000"')
  put(player, "cfg", '"other"')
  put(player, "got", "false")
  put(player, "foods", "3")
  local told = compare(server, player)
  local creative, settings = told.by_key["sync-creative"], told.by_key["sync-settings"]
  check("different creative lists are found", creative ~= nil, told.cards)
  check("different settings are found", settings ~= nil, told.cards)
  check("different foods are found", told.by_key["sync-foods"] ~= nil, told.cards)
  check("different creative lists are a problem", creative ~= nil and creative.level == "Problem", told.cards)
  check("settings that never arrived are told apart from different ones",
    settings ~= nil and settings.title == class("Vintagestory.API.Config.Lang").Get("embalmedeats:doctor-sync-settings-missing"), settings and settings.title or told.cards)
  check_texts(told)
end)

test("doctor sync: lists that were put back agree, and a card says so", function()
  -- Another mod changed the lists on the player's game and Embalmed Eats put them back
  local put_back = class("EmbalmedEats.Decoration.CreativeTabGuard+Restored").__new()
  set(put_back, "Lists", 20)
  call(put_back, "Added.Add", "vintagecreation")
  local mended = build(put_back)
  check("what was put back is in the facts", text(get(mended, "[putBack]")) == "20", text(get(mended, "[putBack]")))
  local told = compare(build(), mended)
  local card = told.by_key["sync-putback"]
  check("the lists agree", told.by_key["sync"] ~= nil and told.by_key["sync"].level == "Ok", told.cards)
  check("a card tells of it, for information", card ~= nil and card.level == "Info", told.cards)
  local plain = card and call(class("EmbalmedEats.Doctor.Finding"), "PlainText", call(told.list, "GetRange", card.at, 1), "en") or "no card"
  check("the card names the tab that was added", has(plain, "vintagecreation"), plain)
  check_texts(told)
end)

test("doctor sync: facts sent along with the check-up are compared", function()
  local tree = class("Vintagestory.API.Datastructures.TreeAttribute").__new()
  for name, value in pairs({ side = "server", topic = "overview", language = "en", player = "" }) do tree:SetString(name, value) end
  call(tree:GetOrAddTreeAttribute("clientfacts"), "SetBytes", "embalmedeats", call(class(facts), "ToBytes", build()))
  tree:GetOrAddTreeAttribute("results")
  call(c.Sapi, "Event.PushEvent", get(class("EmbalmedEats.Doctor.DoctorBridge"), "CollectEvent"), tree)
  check("the check-up has the card of the comparison", get(tree, "[results].[embalmedeats:sync]") ~= nil, get(tree, "[results].Count") .. " cards, not this one")
end)

test("doctor sync: the creative fingerprint counts the foods with our tabs", function()
  -- Ours are added behind a food's own lists, so looking from the end finds them soonest
  local function is_ours(lists)
    for i = lists.Length - 1, 0, -1 do
      local tabs = lists[i] and lists[i].Tabs
      for t = 0, (tabs and tabs.Length or 0) - 1 do
        if tabs[t] and string.sub(tabs[t], 1, 13) == "embalmedeats-" then return true end
      end
    end
    return false
  end
  local count = 0
  for coll in world.Collectibles do
    local lists = coll and coll.Code and coll.CreativeInventoryStacks
    if lists and is_ours(lists) then count = count + 1 end
  end
  local creative = text(get(build(), "[creative]"))
  check("there are foods with our tabs", count > 0, count)
  check("the fingerprint begins with their number", string.sub(creative, 1, #(count .. ":")) == count .. ":", creative .. ", counted " .. count)
end)
