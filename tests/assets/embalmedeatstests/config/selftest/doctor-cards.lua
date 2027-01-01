-- What Embalmed Eats hands Vintage Doctor: cards, its page, and the texts they are made of. The doctor's own events are pushed the way the doctor does,
-- so these run with or without the doctor installed.

local function has(text, piece) return string.find(text or "", piece, 1, true) ~= nil end
local function lang(key) return class("Vintagestory.API.Config.Lang").Get(key) end
local function has_text(key) return class("Vintagestory.API.Config.Lang").HasTranslation(key) end

-- An event's data: texts by name, and "results" for the answers.
local function tree_of(texts)
  local tree = class("Vintagestory.API.Datastructures.TreeAttribute").__new()
  for name, text in pairs(texts) do tree:SetString(name, text) end
  return tree
end
local function push(event, tree) call(c.Sapi, "Event.PushEvent", get(class("EmbalmedEats.Doctor.DoctorBridge"), event), tree) end

-- The cards an event brought: by their key, each with its texts.
local function cards_of(tree)
  local results, cards, count = get(tree, "[results]"), {}, 0
  for i = 0, get(results, "Count") - 1 do
    local one = get(results, "[" .. i .. "]")
    local card = {}
    for _, part in ipairs({ "level", "title", "details", "advice", "fixLabel", "linkLabel" }) do card[part] = call(get(one, "Value"), "GetString", part) or "" end
    cards[get(one, "Key")] = card
    count = count + 1
  end
  return cards, count
end

local function collect(only_mod)
  local tree = tree_of({ side = "server", topic = only_mod and "mod" or "overview", language = "en", player = "" })
  if only_mod then tree:SetString("mod", only_mod) end
  tree:GetOrAddTreeAttribute("results")
  push("CollectEvent", tree)
  return cards_of(tree)
end

local function about(subject, player, held)
  local tree = tree_of({ side = "server", topic = "item", language = "en", player = player, subject = subject })
  if held then
    call(tree, "SetBytes", "held", call(held, "ToBytes"))
    tree:SetString("heldCode", "item:" .. code(held))
  end
  tree:GetOrAddTreeAttribute("results")
  push("AboutEvent", tree)
  return cards_of(tree)
end

local function keys(cards)
  local all = {}
  for key in pairs(cards) do all[#all + 1] = key end
  table.sort(all)
  return #all == 0 and "no cards" or table.concat(all, ", ")
end

-- Cards the doctor would show wrongly.
local function check_cards(what, cards)
  local levels = { ok = true, info = true, warning = true, problem = true }
  for key, card in pairs(cards) do
    local name = what .. ": " .. key
    local all = card.title .. card.details .. card.advice .. card.fixLabel .. card.linkLabel
    check(name .. " is named after the mod", string.sub(key, 1, 13) == "embalmedeats:", key)
    check(name .. " has a title", string.find(card.title, "%S") ~= nil, "it has none")
    check(name .. " has a level the doctor knows", levels[card.level] == true, card.level)
    check(name .. " has all its texts", not has(all, "embalmedeats:doctor-"), all)
  end
end

test("doctor cards: the check-up", function()
  local cards = collect()
  for _, key in ipairs({ "changes", "foods", "methods" }) do
    local card = cards["embalmedeats:" .. key]
    check("there is a card " .. key, card ~= nil, keys(cards))
    check("the card " .. key .. " is ok", card ~= nil and card.level == "ok", card and card.level .. ": " .. card.title .. " / " .. card.details or "no card")
  end
  check_cards("check-up", cards)
  local others, count = collect("someothermod")
  check("no answer for another mod's page", count == 0, keys(others))
  local _, own = collect("embalmedeats")
  check("cards on its own mod's page", own > 0, own)
end)

test("doctor cards: about one item", function()
  local meat = "item:game:redmeat-raw"
  local cards = about(meat, "")
  local card = cards["embalmedeats:about"]
  -- The title without its reason: "Can be preserved, because"
  local whole = class("Vintagestory.API.Config.Lang").Get("embalmedeats:doctor-about-yes", "{0}")
  local yes = string.match(whole, "^%s*([^{]-)%s*{") or ""
  check("the text for 'can be preserved' has a beginning to look for", yes ~= "", whole)
  check("raw meat: a card says it can be preserved", card ~= nil and yes ~= "" and string.sub(card.title, 1, #yes) == yes, card and card.title or keys(cards))
  check("raw meat: the methods are listed", card ~= nil and has(card.details, string.sub(lang("embalmedeats:method-wax"), 2)), card and card.details or keys(cards))

  check("beeswax is in the game", world:GetItem("game:beeswax") ~= nil, "no such item")
  local wax, wax_count = about("item:game:beeswax", "")
  check("no card for beeswax, which nobody would call food", wax_count == 0, keys(wax))
  check("rot is in the game", world:GetItem("game:rot") ~= nil, "no such item")
  local rot = about("item:game:rot", "")
  check("a card says why rot can't be preserved", rot["embalmedeats:about"] ~= nil, keys(rot))

  local held = stack("game:redmeat-raw")
  call(class("EmbalmedEats.Core.Preservation"), "Apply", held, "wax")
  local with_held = about(meat, "", held)
  check("a card about the preserved stack that is held", with_held["embalmedeats:about-held"] ~= nil, keys(with_held))
  check_cards("item", with_held)
  local for_player, player_count = about(meat, "someplayeruid")
  check("the server doesn't answer for a player (their own game does)", player_count == 0, keys(for_player))
end)

test("doctor page: it is offered with a question", function()
  local bridge = class("EmbalmedEats.Doctor.DoctorBridge")
  local tree = tree_of({ side = "server" })
  tree:GetOrAddTreeAttribute("topics")
  push("TopicsEvent", tree)
  local offered = get(tree, "[topics].[" .. get(bridge, "TopicId") .. "]")
  check("the page is offered", offered ~= nil, "no such topic")
  local question = offered and call(offered, "GetString", "question") or ""
  check("the question has a text", has_text(question), question)
end)

-- Asks for a page and looks for what the doctor would show wrongly.
local function check_page(what, argument, must_say)
  local topic = get(class("EmbalmedEats.Doctor.DoctorBridge"), "TopicId")
  local tree = tree_of({ side = "server", topic = topic, argument = argument, language = "en", player = "", request = "selftest" })
  push("PageEvent", tree)
  local texts, styles, indents = get(tree, "[texts].value"), call(tree, "GetBytes", "styles", nil), call(tree, "GetBytes", "indents", nil)
  local count = texts and get(texts, "Count") or 0
  check(what .. ": it has lines", count > 0, count)
  check(what .. ": a style for each line", styles ~= nil and get(styles, "Count") == count, styles and get(styles, "Count") .. " of " .. count or "none")
  check(what .. ": an indent for each line", indents ~= nil and get(indents, "Count") == count, indents and get(indents, "Count") .. " of " .. count or "none")

  local lines, missing, strange = {}, {}, {}
  for i = 0, count - 1 do
    local line = get(texts, "[" .. i .. "]") or ""
    lines[#lines + 1] = line
    if has(line, "embalmedeats:doctor-") then missing[#missing + 1] = line end
  end
  for i = 0, (styles and get(styles, "Count") or 0) - 1 do
    local style = get(styles, "[" .. i .. "]")
    if style > 5 then strange[#strange + 1] = style end
  end
  local first = styles and get(styles, "[0]")
  check(what .. ": it starts with a heading", first == 1, show(first))
  check(what .. ": only styles the doctor knows", #strange == 0, table.concat(strange, ", "))
  check(what .. ": it has all its texts", #missing == 0, table.concat(missing, " / "))
  local all = table.concat(lines, "\n")
  check(what .. ": it says " .. must_say, must_say ~= "" and has(all, must_say), all)

  local fixes, pages = {}, { [topic] = true, mod = true, log = true }
  local names = get(class("EmbalmedEats.Doctor.DoctorFixes"), "All")
  for i = 0, get(names, "Count") - 1 do fixes["embalmedeats:" .. get(names, "[" .. i .. "]")] = true end
  local good, begun, unknown = 0, 0, {}
  for kind, name in string.gmatch(all, "{{(%a+)|([^|{}]*)|[^|{}]*|[^|{}]*}}") do
    if kind == "fix" or kind == "open" then good = good + 1 end
    if kind == "fix" and not fixes[name] or kind == "open" and not pages[name] then unknown[#unknown + 1] = kind .. " " .. name end
  end
  local from = string.find(all, "{{", 1, true)
  while from do
    begun = begun + 1
    from = string.find(all, "{{", from + 2, true)
  end
  check(what .. ": its buttons lead to fixes and pages there are", #unknown == 0, table.concat(unknown, ", "))
  check(what .. ": every button is written right", good == begun, good .. " of " .. begun)
end

test("doctor page: the whole page", function() check_page("whole page", "", lang("embalmedeats:doctor-page-food")) end)
test("doctor page: an item's page", function() check_page("item page", "item game:redmeat-raw", "[[item:game:redmeat-raw]]") end)
test("doctor page: an item there isn't", function() check_page("unknown item page", "item game:nosuchthing", "game:nosuchthing") end)

test("doctor words: every reason and part of the mod has a text", function()
  local reasons = call(class("System.Enum"), "GetNames", class("EmbalmedEats.Core.FoodReason"))
  check("there are reasons", get(reasons, "Count") > 0, get(reasons, "Count"))
  for i = 0, get(reasons, "Count") - 1 do
    local reason = get(reasons, "[" .. i .. "]")
    check("a text for the reason " .. reason, has_text("embalmedeats:doctor-reason-" .. string.lower(reason)), "none")
  end
  local checks = class("EmbalmedEats.Doctor.ModChecks")
  local features = get(checks, "Features")
  check("there are features", get(features, "Count") > 0, get(features, "Count"))
  for i = 0, get(features, "Count") - 1 do
    local feature = get(features, "[" .. i .. "]")
    check("a text for the feature " .. feature, has_text("embalmedeats:doctor-feature-" .. feature), "none")
    check("a text for the part " .. feature, has_text("embalmedeats:doctor-part-" .. feature), "none")
  end
  check("a text for the feature other", has_text("embalmedeats:doctor-feature-other"), "none")
  local display = checks.FeatureOf("display: BlockEntityDisplayCase.TryPut not found")
  check("a failure belongs to the feature it names", display == "display", display)
  local other = checks.FeatureOf("Method not found: X.Y")
  check("a failure that names no feature belongs to 'other'", other == "other", other)
end)

test("doctor file: vintagedoctor.json names the settings file and its known problems", function()
  local asset = call(c.Sapi, "Assets.TryGet", "embalmedeats:config/vintagedoctor.json")
  check("config/vintagedoctor.json is there", asset ~= nil, "no such file")
  if not asset then return end
  local said = call(class("Newtonsoft.Json.Linq.JObject"), "Parse", asset:ToText())
  local function text(token) return token and call(token, "ToString") or "" end
  local wanted, files, listed = get(class("EmbalmedEats.EmbalmedEatsModSystem"), "ConfigFile"), get(said, "[configFiles]"), false
  for i = 0, (files and get(files, "Count") or 0) - 1 do listed = listed or text(get(files, "[" .. i .. "]")) == wanted end
  check("configFiles lists " .. wanted, listed, text(files))
  local problems = get(said, "[knownProblems]")
  local count = problems and get(problems, "Count") or 0
  check("it has known problems", count > 0, count)
  for i = 0, count - 1 do
    local problem = get(problems, "[" .. i .. "]")
    check("known problem " .. i .. " has a match", text(get(problem, "[match]")) ~= "", text(problem))
    check("known problem " .. i .. " has a title", text(get(problem, "[title]")) ~= "", text(problem))
  end
end)
