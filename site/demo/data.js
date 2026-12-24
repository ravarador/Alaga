/* The demo can show two made-up organisations, one for each province whose rules Alaga knows: alberta.js and ontario.js
   say who is there, what their day is like and which rules they go by. P is the one on the screen. Every screen reads it,
   so what only one of them has is asked of it. */
const PLACES = {};
let P;
const inOntario = () => P.id === 'ontario';

/* What both kitchens serve, and both classrooms write down. */
const LUNCHES = [
  'Beef barley soup and a bun',
  'Pasta with lentil sauce',
  'Chicken and vegetable stew',
  'Bean and cheese quesadillas',
  'Vegetable pizza with fruit',
];
const BREAKFASTS = ['Oatmeal with berries', 'Scrambled eggs and toast', 'Yogurt with peaches', 'Banana pancakes', 'Toast with jam'];
const SNACKS = [
  ['Apple slices', 'Cheese and crackers'],
  ['Orange wedges', 'Hummus and pita'],
  ['Carrot sticks and dip', 'Banana bread'],
  ['Pear slices', 'Rice cakes and fruit'],
  ['Blueberry muffins', 'Cucumber and dip'],
];
const EATEN = ['None', 'A little', 'Half', 'Most', 'All'];
const MEALS = ['Breakfast', 'Morning snack', 'Lunch', 'Afternoon snack', 'Dinner'];
const OPENS = 420,
  CLOSES = 1080;
