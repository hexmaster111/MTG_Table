#!/usr/bin/env dotnet


string data =
    """
    A Test of Your Reflexes!, Equip
    Ability, Attack, Item, Magic
    Actualize
    Actualize, Conjure, Trample
    Actualize, Double team
    Actualize, Empower Jace, Heist
    Adamant, Flying
    Adamant, Haste
    Adamant, Menace
    Adamant, Mill
    Adamant, Scry
    Adapt, Exert
    Adapt, Lifelink
    Adapt, Trample
    Addendum, Enchant, Flash
    Affinity, Affinitycycling, Cycling
    Affinity, Cycling, Landcycling, Typecycling
    Affinity, Double strike
    Affinity, Fear
    Affinity, Flying, Surveil
    Affinity, Prototype
    Afflict, Flying
    Afterlife, Bestow
    Aim for the Cursed Amulet, Aim for the Wyvern, Conjure, Fire a Warning Shot
    Airbend, Equip
    Alliance, Flying
    Alliance, Flying, Vigilance
    Alliance, Food, Scry
    Alliance, Seek
    Alliance, Trample
    Amass, Equip
    Amass, First strike
    Amass, Flashback
    Amass, Haste
    Amplify, Trample
    Annihilator, Cycling
    Annihilator, Devoid, Haste, Trample
    Annihilator, Hexproof, Hexproof from
    Ascend, Deathtouch
    Ascend, Treasure
    Assemble, Deathtouch
    Assemble, Menace
    Assemble, Undying
    Assist, Haste, Trample
    Assist, Trample
    Augment, Trample
    Aura Swap, Enchant
    Avian Telepathy, Flying, Surveil
    Backup, First strike
    Backup, Flash, Hexproof
    Backup, Haste
    Backup, Lifelink
    Backup, Vigilance
    Bad Breath, Cycling, Landcycling, Swampcycling, Typecycling
    Banding, Defender
    Bargain, Fight, Trample
    Bargain, Flash, Flying
    Bargain, Flying
    Bargain, Trample
    Basic landcycling, Connive, Cycling, Landcycling, Typecycling
    Basic landcycling, Cycling, Empower Jace, Landcycling, Surveil, Typecycling
    Basic landcycling, Cycling, Landcycling, Surveil, Typecycling
    Basic landcycling, Cycling, Landcycling, Typecycling, Vigilance, Ward
    Battalion, First strike
    Battalion, Flying, Lifelink, Scry
    Battalion, Flying, Vigilance
    Battle Cry, Haste
    Battle Cry, Skulk
    Battle Stations, Begin Negotiations
    Beeeeeeep, Beeeeeeep, Beeeeeeep, Crew
    Behold, Empower Jace, Surveil
    Behold, Flashback
    Behold, Scry
    Behold, Surveil
    Bestow, First strike
    Bestow, Mentor
    Bestow, Trample
    Bestow, Vigilance
    Bigby's Hand
    Blight, Flying
    Blight, Food, Menace
    Blight, Ward
    Blitz, Treasure
    Blizzaga, Blizzara, Blizzard, Tiered
    Blood Drain, Flying
    Bloodrush, Double strike
    Bloodrush, First strike
    Bloodthirst, Flanking
    Bloodthirst, Protection
    Blow Up
    Boil, Food, Mash, Stew
    Bolster, Enchant
    Bolster, First strike
    Bolster, Indestructible
    Breakfast at Dawn, Food, Life of the Party, VIP Line Access, Wake Up!
    Bribe the Guards, Threaten the Merchant, Treasure
    Brontosaurus, Tyrannosaurus Rex
    Buffet, Food, Go to Sleep, Play Games, See a Show
    Bushido, Defender
    Bushido, Flash
    Bushido, Flying, Landwalk, Mountainwalk, Rampage, Trample
    Bushido, Haste
    Byzantium Radiation, Vigilance
    Calim's Breath, Conjure, Flying, Ward
    Celebration, Equip
    Celebration, First strike
    Celebration, Haste
    Champion, First strike, Vigilance
    Champion, Flying
    Changeling, Flash
    Changeling, Lifelink
    Changeling, Seek
    Changeling, Vigilance
    Channel, Conjure
    Channel, Defender, Reach
    Channel, Draft from a spellbook
    Channel, First strike
    Channel, Haste, Trample
    Channel, Landfall
    Channel, Reach
    Chaos Control, Haste
    Chaosbringer, Equip, Job select
    Chef's Knife
    Chroma, Haste
    Chroma, Mill
    Chroma, Trample
    Cipher, Mill
    Clash, Defender
    Clash, Enchant
    Clash, Flying
    Clash, Mill
    Cloak, Conjure, Disguise, Flying
    Cloak, Disguise, Seek
    Collect evidence, Conjure, Flying
    Collect evidence, Flying, Mill
    Collect evidence, Investigate
    Collect evidence, Reach
    Conjure Elemental
    Conjure, Corrupted, Seek, Toxic
    Conjure, Corrupted, Toxic
    Conjure, Deathtouch, Flying
    Conjure, Deathtouch, Infusion
    Conjure, Deathtouch, Ninjutsu
    Conjure, Deathtouch, Renew
    Conjure, Descend
    Conjure, Discover, Haste, Trample
    Conjure, Domain, Flying
    Conjure, Double strike
    Conjure, Double team, Flying
    Conjure, Double team, Haste
    Conjure, Double team, Menace
    Conjure, Double team, Scry
    Conjure, Double, Trample
    Conjure, Draft from a spellbook
    Conjure, Eerie
    Conjure, Empower Jace
    Conjure, Enchant
    Conjure, Enlist, Haste
    Conjure, Equip, For Mirrodin!
    Conjure, Evoke, Wither
    Conjure, Exalted, Repartee
    Conjure, Flash
    Conjure, Flash, Flying
    Conjure, Flying, Haste
    Conjure, Flying, Lifelink
    Conjure, Flying, Mill, Ward
    Conjure, Flying, Vigilance
    Conjure, Haste, Indestructible
    Conjure, Haste, Menace
    Conjure, Haste, Warp
    Conjure, Impending, Manifest, Seek
    Conjure, Improvise
    Conjure, Indestructible
    Conjure, Intensity
    Conjure, Lifelink
    Conjure, Manifest, Manifest dread
    Conjure, Max speed, Menace, Start your engines!
    Conjure, Max speed, Start your engines!
    Conjure, Prototype
    Conjure, Prowess, Trample
    Conjure, Reach
    Conjure, Reconfigure
    Conjure, Station
    Conjure, Storm
    Conjure, Suspend
    Conjure, Threshold
    Conjure, Transform
    Conjure, Unearth
    Conjure, Valiant
    Conjure, Warp
    Connive, Double strike
    Connive, Enchant
    Connive, Seek
    Connive, Ward
    Conspire, Mill
    Constellation, Reach
    Constellation, Vigilance
    Converge, Flashback
    Converge, Vigilance
    Convoke, Devour, Flying
    Convoke, Draft from a spellbook
    Convoke, Equip
    Convoke, Flying, Haste
    Convoke, Hexproof
    Convoke, Seek
    Corrupted Metalcraft, Vigilance
    Corrupted, Enchant, Flash
    Corrupted, Vigilance
    Cosplay, Science
    Covercast, Intensity
    Crew, Cycling, Explore
    Crew, Deathtouch, Lifelink, Menace
    Crew, Draft from a spellbook
    Crew, Draft from a spellbook, Flying, Vigilance
    Crew, Firebending
    Crew, First strike, Haste, Trample
    Crew, Haste, Incubate, Transform
    Crew, Menace, Mill
    Crew, Reach
    Crew, Toxic
    Crown of Madness, Goad
    Cumulative upkeep, Fear, Flying
    Cumulative upkeep, Flying, Trample
    Cumulative upkeep, Protection
    Cura, Curaga, Cure, Tiered
    Cure Cancer, Flying, Turn People into Dinosaurs
    Cybernetic Senses, Flying, Power-up
    Cycling, Deathtouch, Food, Landcycling, Swampcycling, Typecycling
    Cycling, Defender
    Cycling, Defender, First strike
    Cycling, Defender, Islandcycling, Landcycling, Plainscycling, Typecycling
    Cycling, First strike
    Cycling, Flash, Typecycling, Wizardcycling
    Cycling, Flashback
    Cycling, Forestcycling, Landcycling, Reach, Typecycling
    Cycling, Halflingcycling
    Cycling, Haste, Landcycling, Mountaincycling, Trample, Typecycling
    Cycling, Haste, Landcycling, Mountaincycling, Typecycling
    Cycling, Islandcycling, Landcycling, Typecycling, Vigilance
    Cycling, Islandcycling, Landcycling, Typecycling, Ward
    Cycling, Islandcycling, Landcycling, Typecycling, Waterbend
    Cycling, Landcycling, Landfall, Plainscycling, Typecycling
    Cycling, Landcycling, Menace, Swampcycling, Typecycling
    Cycling, Landcycling, Mountaincycling, Reach, Trample, Typecycling
    Cycling, Landcycling, Swampcycling, Typecycling, Ward
    Cycling, Unearth
    Dash Attack, Foot Toss, Jump Kick
    Dash, Trample
    Daybound, Transform
    Death Gigas, Galian Beast, Hellmasker, Tiered
    Death Ray, Disintegration Ray
    Deathtouch, Delirium, Mill
    Deathtouch, Descend
    Deathtouch, Devoid
    Deathtouch, Disappear
    Deathtouch, Empower Jace, Surveil
    Deathtouch, Flash, Flying, Monstrosity
    Deathtouch, Flying, Megamorph
    Deathtouch, Food
    Deathtouch, Haste, Hexproof, Reach, Vigilance
    Deathtouch, Heroic
    Deathtouch, Landfall, Reach
    Deathtouch, Landfall, Vigilance
    Deathtouch, Mobilize, Surveil
    Deathtouch, Prototype
    Deathtouch, Prowess
    Deathtouch, Renown
    Deathtouch, Saddle
    Deathtouch, Scavenge
    Deathtouch, Skulk
    Deathtouch, Specialize
    Deathtouch, Squad
    Deathtouch, Vivid
    Defender, Delirium, Flying
    Defender, Eerie
    Defender, Evolve
    Defender, Flying, Kicker
    Defender, Flying, Morph
    Defender, Flying, Proliferate
    Defender, Flying, Surveil, Vigilance
    Defender, Flying, Wither
    Defender, Hellbent
    Defender, Indestructible, Monstrosity
    Defender, Kicker
    Defender, Learn
    Defender, Magecraft
    Defender, Mantle of Inspiration
    Defender, Menace
    Defender, Reach, Regenerate
    Defender, Transmute
    Defender, Venture into the dungeon
    Delirium, Enchant
    Delirium, Landfall, Mill
    Descend, Flying
    Descend, Trample
    Destroy the Relic, Use the Relic
    Dethrone, First strike
    Dethrone, Hexproof
    Devoid, Enchant
    Devoid, First strike
    Devoid, Flying, Forestwalk, Landwalk, Protection, Trample
    Devoid, Flying, Ingest
    Devoid, Flying, Vigilance
    Devoid, Ingest, Trample
    Devoid, Landfall, Reach
    Devoid, Myriad
    Devour, Flash, Vigilance
    Devour, Flying, Haste
    Disappear, Flying
    Disappear, Flying, Scry
    Disappear, Food
    Disappear, Lifelink
    Disappear, Trample
    Discover, Equip
    Discover, In You, All Things Are Possible, Reach, Vigilance
    Disguise, Double strike, Trample
    Disguise, Equip
    Disguise, Flying, Investigate
    Disguise, Flying, Lifelink
    Disguise, Flying, Surveil
    Disguise, Flying, Vigilance
    Disguise, Haste, Trample, Ward
    Disguise, Reach
    Disguise, Vigilance
    Distract the Horde, Partner
    Doctor's companion, Ward
    Domain, Equip
    Domain, Read Ahead
    Domain, Seek, Vigilance
    Double agenda, Hidden agenda
    Double strike, Draft from a spellbook
    Double strike, Flying, Megamorph
    Double strike, Haste, Trample, Treasure, Treasure Hunter
    Double strike, Haste, Vigilance
    Double strike, Landfall
    Double strike, Morph
    Double strike, Prototype
    Double strike, Reach, Trample, Ward
    Double strike, Seek
    Double strike, Specialize
    Double strike, Toxic
    Double strike, Undying
    Double strike, Vivid
    Double team, Draft from a spellbook, Flying
    Double team, Endure
    Double team, Flurry
    Double, Double strike
    Double, Final Heaven, Meteor Strikes, Somersault, Tiered, Triple
    Double, Incubate, Transform
    Double, Menace
    Double, Pack tactics
    Double, Power-up, Vigilance
    Double, Proliferate
    Double, Renew
    Double, Rulebreaker
    Double, Splice
    Double, Sunburst
    Draft from a spellbook, Empower Jace
    Draft from a spellbook, Enchant
    Draft from a spellbook, Equip, For Mirrodin!
    Draft from a spellbook, Flying, Ward
    Draft from a spellbook, Food
    Draft from a spellbook, Haste, Treasure
    Draft from a spellbook, Hexproof, Hexproof from
    Draft from a spellbook, Proliferate
    Draft from a spellbook, Reach
    Draft from a spellbook, Survival
    Draft from a spellbook, Valiant
    Draft from a spellbook, Ward
    Earthbend, Fight
    Earthbend, Flashback
    Earthbend, Food
    Earthbend, Scry
    Echo, Flying, Vigilance
    Echo, Landwalk, Mountainwalk
    Echo, Shroud
    Eerie, Flying, Lifelink
    Eerie, Flying, Surveil
    Eerie, Flying, Vigilance
    Eerie, Mill
    Eerie, Vigilance
    Enchant, Fathomless descent, Mill
    Enchant, Ferocious
    Enchant, First strike
    Enchant, First strike, Trample
    Enchant, Flash, Food
    Enchant, Flash, Treasure
    Enchant, Goad, Suspect
    Enchant, Incubate, Transform
    Enchant, Intensity
    Enchant, Max speed, Start your engines!
    Enchant, Morph
    Enchant, Plot
    Enchant, Prepared
    Enchant, Proliferate
    Enchant, Ripple
    Enchant, Shroud
    Enchant, Surveil
    Enchant, Suspend
    Enchant, Teamwork
    Enchant, Waterbend
    Endure, Landfall, Seek
    Endure, Lifelink
    Endure, Menace
    Endure, Reach
    Enlist, Flying
    Enlist, Seek, Survival
    Enlist, Trample
    Enlist, Vigilance
    Enlist, Ward
    Entwine, Regenerate
    Equip, Explore
    Equip, Fight
    Equip, Forecast
    Equip, Gae Bolg, Job select
    Equip, Gift
    Equip, Heal, Regenerate
    Equip, Job select, Murasame
    Equip, Seek
    Equip, Sunburst
    Equip, Venture into the dungeon
    Equip, Void
    Escape, Mill
    Escape, Reach
    Everypony's Invited, Treasure
    Evoke, Haste, Lifelink
    Evolve, Investigate
    Evolve, Menace
    Ew-minance
    Exalted, First strike
    Exalted, Heal, Regenerate
    Exalted, Reach
    Exalted, Shadow
    Exalted, Trample
    Exhaust, Flying
    Exhaust, Flying, Vigilance
    Exhaust, Haste
    Exhaust, Prowess
    Exhaust, Reach, Trample
    Exhaust, Seek, Surveil
    Exhaust, Waterbend
    Exploit, Menace
    Explore, Flashback
    Explore, Flying, Vigilance
    Extort, Investigate
    Extort, Vigilance
    Face a dilemma, Flying, Vigilance
    Fading, Flying
    Family Gathering, Family gathering
    Family Gathering, Family gathering, Food, Scry
    Fateful hour, Vigilance
    Fateseal, Scry
    Fear, Flash, Flying
    Fear, Haste
    Fear, Modular
    Fear, Persist
    Fear, Soulshift
    Fear, Threshold
    Federation, Flying
    Fight, Flash, Haste
    Fight, Food
    Fight, Gift
    Fight, Reach
    Fight, Specialize
    Fight, Strike first, Strike hard
    Fight, Strive
    Fight, Teamwork
    Fira, Firaga, Fire, Tiered
    Firebending, Menace
    First strike, Flying, Megamorph
    First strike, Goad
    First strike, Haste, Seek
    First strike, Heist, Treasure
    First strike, Infect
    First strike, Kicker
    First strike, Lifelink, Seek
    First strike, Magecraft
    First strike, Menace, Vigilance
    First strike, Mill, Reach
    First strike, Partner, Partner with
    First strike, Provoke
    First strike, Rage Beyond Death, Specialize
    First strike, Raid, Reach, Treasure
    First strike, Reckless Behavior
    First strike, Reconfigure
    First strike, Ripple
    First strike, Rulebreaker
    First strike, Scry
    First strike, Slayers of Agnomakhos
    First strike, Threshold
    First strike, Trample, Vigilance
    First strike, Wither
    Flash, Flying, Haste, Trample
    Flash, Flying, Increment, Trample
    Flash, Flying, Kicker
    Flash, Flying, Psychic Defense
    Flash, Flying, Scry
    Flash, Flying, Wasp's Sting
    Flash, Forestwalk, Landwalk
    Flash, Heist
    Flash, Intangibility
    Flash, Manifest, Manifest dread
    Flash, Persist
    Flash, Reach, Trample, Vigilance
    Flash, Reach, Treasure
    Flash, Sunburst
    Flash, Threshold
    Flash, Valiant
    Flashback, Transform
    Flurry, Flying
    Flurry, Flying, Haste, Vigilance
    Flurry, Flying, Vigilance
    Flurry, Haste
    Flurry, Scry
    Flying, Food, Scry, Vigilance
    Flying, Go to Sleep, Investigate, Treasure
    Flying, Goad, Protection, Trample
    Flying, Grandeur, Haste
    Flying, Haste, Indestructible, Treasure
    Flying, Haste, Lifelink, Treasure, Vigilance
    Flying, Haste, Max speed, Start your engines!
    Flying, Haste, Power-up
    Flying, Haste, Protection
    Flying, Haste, Saddle
    Flying, Haste, Sonic Rainboom
    Flying, Heist
    Flying, Heroic, Scry
    Flying, Inspired, Mill
    Flying, Investigate, Seek
    Flying, Investigate, Support, Vigilance
    Flying, Kicker, Seek
    Flying, Kinship
    Flying, Landwalk, Swampwalk
    Flying, Law and Ardor, Lifelink
    Flying, Lifelink, Mobilize
    Flying, Lifelink, Plot
    Flying, Lifelink, Saddle
    Flying, Lifelink, Scry
    Flying, Lifelink, Treasure
    Flying, Lure the Unwary
    Flying, Madness
    Flying, Mayhem, Menace
    Flying, Megamorph, Trample
    Flying, Megamorph, Vigilance
    Flying, Melee
    Flying, Metalcraft, Mill
    Flying, Mobilize
    Flying, Mono Eminence, Partner
    Flying, Morph, Trample
    Flying, Opus, Vigilance
    Flying, Prototype
    Flying, Prototype, Scry
    Flying, Provoke
    Flying, Recruit
    Flying, Regenerate, Trample
    Flying, Regenerate, Vigilance
    Flying, Role token
    Flying, Rulebreaker
    Flying, Saddle
    Flying, Scavenge
    Flying, Scry, Ward
    Flying, Scry, Ward, Waterbend
    Flying, Seek, Toxic
    Flying, Seek, Trample
    Flying, Seek, Treasure
    Flying, Seek, Ward
    Flying, Shadow
    Flying, Specialize
    Flying, Split second
    Flying, Surveil, Vigilance, Ward
    Flying, Surveil, Warp
    Flying, Suspect
    Flying, Threshold, Vigilance
    Flying, Toxic Spores
    Flying, Vigilance, Web-slinging
    Flying, Vivid
    Flying, Void
    Flying, Waterbend
    Follow the 3rd Rule, Follow the 98th Rule
    Food, Gelato, Pasta, Pizza, Scry
    Food, Goad
    Food, Hexproof, Hexproof from, Treasure
    Food, Investigate, Sixty-Six Seconds
    Food, Mill, Treasure
    Food, Raid
    Food, Seek
    Food, The Goose Laid an Egg, The Goose is Loose
    Food, Vigilance
    Food, Void
    Forage, Kicker, Seek
    Forage, Offspring
    Forage, Reach
    Forestwalk, Landwalk, Protection
    Forestwalk, Landwalk, Swampwalk
    Foretell, Haste, Trample
    Foretell, Vigilance
    Formidable, Trample
    Formidable, Vigilance
    Freerunning, Menace
    Frenzy
    GOOOOAAAALLL!
    Gather Your Courage, Run and Hide
    Gathered Swarm
    Ghost, Standoff
    Gift of Tiamat
    Gift, Seek
    Goad, Menace, Reach
    Goad, Prowess
    Goad, Red-Eye, Song of the Ood
    Goad, Scry
    Goad, Vicious Mockery
    Golden Rule
    Gotta Go Fast, Haste, Treasure
    Graft, Regenerate
    Grumpy Co-play
    Gust of Wind
    Harmonize, Seek
    Haste, Infect
    Haste, Infect, Trample
    Haste, Inspired
    Haste, Modular
    Haste, Morbid
    Haste, Morph, Trample
    Haste, Partner, Partner with
    Haste, Plot
    Haste, Proliferate
    Haste, Protection, Vigilance
    Haste, Prototype
    Haste, Provoke
    Haste, Seek
    Haste, Specialize
    Haste, Survival
    Haste, Toxic
    Haste, Tribute
    Haste, Undergrowth
    Haste, Valiant, Vigilance
    Heist, Void, Warp
    Heist, Ward
    Hellbent, Madness
    Hexproof, Hexproof from, Scry
    Hexproof, Hexproof from, Specialize
    Hexproof, Indestructible, Trample
    Horsemanship, Partner
    I Am Klingon, I Am Starfleet
    Increment, Reach
    Increment, Surveil
    Increment, Ward
    Incubate, Lifelink, Transform
    Incubate, Surveil, Transform
    Infect, Lifelink
    Infect, Proliferate
    Infect, Protection
    Infesting Spores
    Infusion, Menace
    Infusion, Reach, Vigilance
    Infusion, Vigilance
    Infusion, Ward
    Inspired, Intimidate
    Inspired, Regenerate
    Intensity, Menace
    Interfere, Observe
    Investigate, Populate, Proliferate, Regenerate, Replicate
    Investigate, Seek, Vigilance
    Investigate, Solved
    Islandwalk, Landwalk, Mill, Swampwalk
    Islandwalk, Landwalk, Phasing
    It's Probably Nothing, Proliferate, Scry, That Could Actually Be Dangerous
    Judge Call!
    Jump, Jump-start, Seek, Start your engines!
    Kicker, Trample, Vigilance
    Kicker, Vanishing
    Kicker, Vigilance
    Kill, Stun
    Kinship, Mill
    Landfall, Manifest, Manifest dread
    Landfall, Menace
    Landfall, Menace, Seek
    Landfall, Shroud
    Landfall, Warp
    Landwalk, Legendary landwalk
    Landwalk, Nonbasic landwalk
    Landwalk, Regenerate
    Law and Ardor
    Learn, Seek
    Legal Justice, Street Justice, Teamwork
    Level Up, Regenerate
    Level Up, Scry
    Level Up, Vigilance
    Lifelink, Menace, Toxic
    Lifelink, Menace, Trample, Will of the council
    Lifelink, Mold Harvest
    Lifelink, Monstrosity
    Lifelink, Reach, Trample, Ward
    Lifelink, Reconfigure
    Lifelink, Renew
    Lifelink, Role token
    Lifelink, Saddle
    Lifelink, Seek
    Lifelink, Splice
    Low Gravity
    Manifest, Manifest dread, Rebound
    Manifest, Manifest dread, Survival
    Manifest, Vigilance
    Max speed, Reach, Start your engines!
    Max speed, Start your engines!, Trample
    Max speed, Start your engines!, Vigilance
    Megamorph, Regenerate
    Megamorph, Trample
    Melee, Trample
    Menace, Mobilize
    Menace, Persist
    Menace, Reach, Trample, Ward
    Menace, Repartee
    Menace, Riot
    Menace, Scry
    Menace, Seek
    Menace, Sneak
    Menace, Soulshift
    Menace, Surge
    Menace, Void
    Mill, Morph
    Mill, Phasing
    Mill, Prowess
    Mill, Raid
    Mill, Read Ahead
    Mill, Saddle
    Mill, Shadow
    Mill, Waterbend
    Mirran Victory, Phyrexian Victory
    Molting Exoskeleton
    Monstrosity, Protection, Trample
    Morbid, Populate
    Morbid, Reach
    Morbid, Ward
    Morph, Scry
    Morph, Vigilance
    Ninjutsu, Seek
    No Mercy, Trample
    Of the Obsidian Order, Plain, Simple Garak
    Opus, Trample
    Origami-Fu
    Pack tactics, Reach, Venture into the dungeon
    Pack tactics, Trample
    Parley, Trample
    Partner, Partner with, Reach
    Persist, Wither
    Phasing, Trample
    Plot, Reach
    Plot, Surveil
    Power to Engines, Power to Life Support, Surveil
    Power-up, Prowess, Trample
    Power-up, Vigilance
    Praise Him
    Proliferate, Reach
    Proliferate, Seek
    Proliferate, Ward
    Protection, Reach
    Protection, Soulshift
    Protection, Trample
    Provoke, Trample
    Provoke, Ward
    Prowess, Trample
    Prowess, Treasure
    Prowess, Ward
    Psionic Adept
    Psychic Blades
    Rat Tail, Treasure
    Reach, Reconfigure
    Reach, Renew
    Reach, Scry
    Reach, Scry, Vigilance
    Reach, Seek
    Reach, Soulshift
    Reach, Specialize, Trample, Ward
    Reach, Strange new worlds, Vigilance
    Reach, Surveil
    Reach, Trample, Vivid
    Reach, Vigilance, Ward
    Reach, Void
    Reach, Wither
    Reconfigure, Ward
    Recruit, Vigilance
    Regenerate, Threshold, Trample
    Regenerate, Unleash
    Regenerate, Wither
    Remain Fused, Surgical Separation
    Renew, Trample
    Repair the Timeline, Rewrite the Past
    Repartee, Surveil
    Rule Zero, Scry
    Saddle, Seek
    Scavenge, Trample
    Scry, Suspended Animation
    Scry, Valiant
    Seek, Specialize, Wild Shape
    Seek, Trample
    Seek, Treasure
    Seek, Vivid
    Seek, Warp
    Seismic Takedown
    Shaka, When the Walls Fell, Temba, His Arms Wide
    Shroud, Split second
    Shroud, Trample
    Slayers of Agnomakhos, Vigilance
    Solved, Surveil
    Sonic Attack
    Soulshift, Trample
    Soulshift, Vigilance
    Spiked Retribution
    Split second, Treasure
    Start your engines!, Treasure
    Station, Surveil
    Still Point in Time
    Storied, Vigilance
    Storm, Trample
    Surveil, Treasure
    Surveil, Void
    Take 59 Flights of Stairs, Take the Elevator
    Teamwork, Treasure
    Threshold, Trample
    Thundaga, Thundara, Thunder, Tiered
    Trade Routes
    Training, Vigilance
    Transfigure
    Treasure, Venture into the dungeon
    Unbreakable Skin
    Warp-Strike
    Weird Insight
    """;


HashSet<string> keywords = new();

var lines = data.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

foreach (var line in lines)
{
    var parts = line.Split(',', StringSplitOptions.RemoveEmptyEntries);

    foreach (var part in parts)
    {
        keywords.Add(part.Trim());
    } 
}

foreach (var kw in keywords)
{
    Console.WriteLine(kw);
}

Console.WriteLine($"Keyword Count: {keywords.Count}");
