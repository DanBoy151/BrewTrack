# Project Overview

Currently use a combination of Spreadsheets and Software in order to track my brewing related activities.
Brewfather manages my recipes, inventory, fermentation/conditioning details and review notes
KegKing scales track the remaining volume within kegs connected to taps
Excel Sheet manages future batch plans, deadlines for brewing, conditioning and packaging, Keg inventory management (what type of kegs, what beer and expected completion) Maps filled kegs to taps, Competition entry tracking and deadline management, etc
Selfhosted Docmost instance containing a homebrew wiki

In order to understand the current state of play for my home brewery involves checking across all of the applications.
The aim of this project is two part. 
Part 1 - replace the use of the spreadsheet with a software application
Part 2- create a dashboard which will pull information from all applications and has the ability to show a single view of the state of play of my home brewery. It should allow management and adjustment of details from within the dashboard application.

### Spreadsheet Replacement

#### Brew Tracking

Currently i utilise a spreadsheet in order to track my brew schedule, it shows a weekly calendar and the fermenters i have available. I block out the required weeks under a fermenter for each planned brew, these are all shown in different colours to make it easy to distinguish. I often change the brews, shorten or lengthen the time in fermenter and add/remove fermenters.
The replacement should be easy to use - drag and drop, simple ui to allow for adding, removing and editing brews and their tagged fermenter, adding and removing fermenters, viewing historical and future brews.
Ideally in the future it will be possible to tag a recipe & Batch ID from Brewfather to the item brew within the tracker

#### Keg Management

Currently i have a list of all of my kegs and their info (volume). I record against them the beer currently in or planned to be in, when they will likely be empty and when/what they will be re-filled with. This tracks a couple of months in advance (8 weeks) by week. Keg inventory often changes (adding/removing of kegs), loaning out of kegs, etc.

Ideally in the future this will link up to the brew tracking, so a beer can be managed through fermentation and be tagged to a keg.
This is ok as a separate UI control. Possibly in the future when brewfather batch is updated to conditioning it will update the keg management


#### Tap Management 

I track the beer taps i have around the house, the beers that are currently on them and an ongoing frequently updated plan as to what beers will be on next. This tracking in the future will include live updates of the volume remaining. 
A Keg (and its beer) will be linked to a tap while serving, this can be updated at any point, to either change, add or remove a beer, add/remove a tap. Taps can be grouped into locations, taps have a type - normal, side pour, beer engine, flow control, etc

### Ingredient Dashboard

I maintain a list outlining a summary of the used ingredients (item, type & weight used) and styles per year. seperated into Malts, Hops, Yeast, Styles.
I track this per year, but would also like to see the overall summary. Currently this information is entered by hand but would like to have it pulled through automatically from brewed brewfather batches.
I also have pie charts showing overall breakdown of beer styles and hops used, by both year and overall.

### Brewer of the year/Competition Entry Tracking

For each year i track my attempt to win Brewer of the Year and entering of competitions. Tracking the competitions for the year, their entry deadlines, their judging day, and my nominated brewing and conditioning deadline. This is all visible on a week by week calendar. 
I track the styles eligible for the comp, my planned entries for each of the comps and what styles they will be entered into. Their resulting score and feedback and whether the beer placed  (and where it placed). I track the overall medals ive received per comp (gold, silver, bronze). they should be visible to see within a UI. 