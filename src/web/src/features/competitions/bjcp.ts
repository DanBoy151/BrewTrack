/**
 * The BJCP Beer Style Guidelines, 2021 edition (the current one for beer): each numbered category and the styles in it. A style
 * is stored on a competition and an entry as its label, such as "18B American Pale Ale", so a competition does not break if this
 * list is later brought up to date.
 *
 * Mead and cider have their own guidelines and are not listed. A competition that takes them can add its own styles by name.
 */
export interface BjcpCategory {
  code: string
  name: string
  styles: { code: string; name: string }[]
}

const c = (code: string, name: string, styles: [string, string][]): BjcpCategory => ({
  code,
  name,
  styles: styles.map(([styleCode, styleName]) => ({ code: styleCode, name: styleName })),
})

export const BJCP_2021: BjcpCategory[] = [
  c('1', 'Standard American Beer', [['1A', 'American Light Lager'], ['1B', 'American Lager'], ['1C', 'Cream Ale'], ['1D', 'American Wheat Beer']]),
  c('2', 'International Lager', [['2A', 'International Pale Lager'], ['2B', 'International Amber Lager'], ['2C', 'International Dark Lager']]),
  c('3', 'Czech Lager', [['3A', 'Czech Pale Lager'], ['3B', 'Czech Premium Pale Lager'], ['3C', 'Czech Amber Lager'], ['3D', 'Czech Dark Lager']]),
  c('4', 'Pale Malty European Lager', [['4A', 'Munich Helles'], ['4B', 'Festbier'], ['4C', 'Helles Bock']]),
  c('5', 'Pale Bitter European Beer', [['5A', 'German Leichtbier'], ['5B', 'Kölsch'], ['5C', 'German Helles Exportbier'], ['5D', 'German Pils']]),
  c('6', 'Amber Malty European Lager', [['6A', 'Märzen'], ['6B', 'Rauchbier'], ['6C', 'Dunkles Bock']]),
  c('7', 'Amber Bitter European Beer', [['7A', 'Vienna Lager'], ['7B', 'Altbier'], ['7C', 'Kellerbier']]),
  c('8', 'Dark European Lager', [['8A', 'Munich Dunkel'], ['8B', 'Schwarzbier']]),
  c('9', 'Strong European Beer', [['9A', 'Doppelbock'], ['9B', 'Eisbock'], ['9C', 'Baltic Porter']]),
  c('10', 'German Wheat Beer', [['10A', 'Weissbier'], ['10B', 'Dunkles Weissbier'], ['10C', 'Weizenbock']]),
  c('11', 'British Bitter', [['11A', 'Ordinary Bitter'], ['11B', 'Best Bitter'], ['11C', 'Strong Bitter']]),
  c('12', 'Pale Commonwealth Beer', [['12A', 'British Golden Ale'], ['12B', 'Australian Sparkling Ale'], ['12C', 'English IPA']]),
  c('13', 'Brown British Beer', [['13A', 'Dark Mild'], ['13B', 'British Brown Ale'], ['13C', 'English Porter']]),
  c('14', 'Scottish Ale', [['14A', 'Scottish Light'], ['14B', 'Scottish Heavy'], ['14C', 'Scottish Export']]),
  c('15', 'Irish Beer', [['15A', 'Irish Red Ale'], ['15B', 'Irish Stout'], ['15C', 'Irish Extra Stout']]),
  c('16', 'Dark British Beer', [['16A', 'Sweet Stout'], ['16B', 'Oatmeal Stout'], ['16C', 'Tropical Stout'], ['16D', 'Foreign Extra Stout']]),
  c('17', 'Strong British Ale', [['17A', 'British Strong Ale'], ['17B', 'Old Ale'], ['17C', 'Wee Heavy'], ['17D', 'English Barleywine']]),
  c('18', 'Pale American Ale', [['18A', 'Blonde Ale'], ['18B', 'American Pale Ale']]),
  c('19', 'Amber and Brown American Beer', [['19A', 'American Amber Ale'], ['19B', 'California Common'], ['19C', 'American Brown Ale']]),
  c('20', 'American Porter and Stout', [['20A', 'American Porter'], ['20B', 'American Stout'], ['20C', 'Imperial Stout']]),
  c('21', 'IPA', [
    ['21A', 'American IPA'],
    ['21B', 'Specialty IPA: Belgian IPA'],
    ['21B', 'Specialty IPA: Black IPA'],
    ['21B', 'Specialty IPA: Brown IPA'],
    ['21B', 'Specialty IPA: Brut IPA'],
    ['21B', 'Specialty IPA: New England IPA'],
    ['21B', 'Specialty IPA: Red IPA'],
    ['21B', 'Specialty IPA: Rye IPA'],
    ['21B', 'Specialty IPA: White IPA'],
  ]),
  c('22', 'Strong American Ale', [['22A', 'Double IPA'], ['22B', 'American Strong Ale'], ['22C', 'American Barleywine'], ['22D', 'Wheatwine']]),
  c('23', 'European Sour Ale', [
    ['23A', 'Berliner Weisse'], ['23B', 'Flanders Red Ale'], ['23C', 'Oud Bruin'], ['23D', 'Lambic'], ['23E', 'Gueuze'], ['23F', 'Fruit Lambic'], ['23G', 'Gose'],
  ]),
  c('24', 'Belgian Ale', [['24A', 'Witbier'], ['24B', 'Belgian Pale Ale'], ['24C', 'Bière de Garde']]),
  c('25', 'Strong Belgian Ale', [['25A', 'Belgian Blond Ale'], ['25B', 'Saison'], ['25C', 'Belgian Golden Strong Ale']]),
  c('26', 'Monastic Ale', [['26A', 'Belgian Single'], ['26B', 'Belgian Dubbel'], ['26C', 'Belgian Tripel'], ['26D', 'Belgian Dark Strong Ale']]),
  c('27', 'Historical Beer', [['27A', 'Historical Beer']]),
  c('28', 'American Wild Ale', [['28A', 'Brett Beer'], ['28B', 'Mixed-Fermentation Sour Beer'], ['28C', 'Wild Specialty Beer']]),
  c('29', 'Fruit Beer', [['29A', 'Fruit Beer'], ['29B', 'Fruit and Spice Beer'], ['29C', 'Specialty Fruit Beer']]),
  c('30', 'Spiced Beer', [['30A', 'Spice, Herb, or Vegetable Beer'], ['30B', 'Autumn Seasonal Beer'], ['30C', 'Winter Seasonal Beer']]),
  c('31', 'Alternative Fermentables Beer', [['31A', 'Alternative Grain Beer'], ['31B', 'Alternative Sugar Beer']]),
  c('32', 'Smoked Beer', [['32A', 'Classic Style Smoked Beer'], ['32B', 'Specialty Smoked Beer']]),
  c('33', 'Wood Beer', [['33A', 'Wood-Aged Beer'], ['33B', 'Specialty Wood-Aged Beer']]),
  c('34', 'Specialty Beer', [['34A', 'Clone Beer'], ['34B', 'Mixed-Style Beer'], ['34C', 'Experimental Beer']]),
  c('X', 'Provisional Styles', [
    ['X1', 'Dorada Pampeana'], ['X2', 'IPA Argentina'], ['X3', 'Italian Grape Ale'], ['X4', 'Catharina Sour'], ['X5', 'New Zealand Pilsner'],
  ]),
]

/** The label a style is stored under: its code and name. */
export const styleLabel = (style: { code: string; name: string }): string => `${style.code} ${style.name}`
