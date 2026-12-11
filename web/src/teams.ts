/** Display names and primary/secondary colours for the 30 NBA teams. */
export interface TeamInfo { city: string; name: string; c1: string; c2: string }

export const TEAMS: Record<string, TeamInfo> = {
  ATL: { city: 'Atlanta', name: 'Hawks', c1: '#E03A3E', c2: '#C1D32F' },
  BOS: { city: 'Boston', name: 'Celtics', c1: '#007A33', c2: '#BA9653' },
  BKN: { city: 'Brooklyn', name: 'Nets', c1: '#111111', c2: '#FFFFFF' },
  CHA: { city: 'Charlotte', name: 'Hornets', c1: '#1D1160', c2: '#00788C' },
  CHI: { city: 'Chicago', name: 'Bulls', c1: '#CE1141', c2: '#111111' },
  CLE: { city: 'Cleveland', name: 'Cavaliers', c1: '#860038', c2: '#FDBB30' },
  DAL: { city: 'Dallas', name: 'Mavericks', c1: '#00538C', c2: '#B8C4CA' },
  DEN: { city: 'Denver', name: 'Nuggets', c1: '#0E2240', c2: '#FEC524' },
  DET: { city: 'Detroit', name: 'Pistons', c1: '#C8102E', c2: '#1D42BA' },
  GSW: { city: 'Golden State', name: 'Warriors', c1: '#1D428A', c2: '#FFC72C' },
  HOU: { city: 'Houston', name: 'Rockets', c1: '#CE1141', c2: '#C4CED4' },
  IND: { city: 'Indiana', name: 'Pacers', c1: '#002D62', c2: '#FDBB30' },
  LAC: { city: 'LA', name: 'Clippers', c1: '#C8102E', c2: '#1D428A' },
  LAL: { city: 'Los Angeles', name: 'Lakers', c1: '#552583', c2: '#FDB927' },
  MEM: { city: 'Memphis', name: 'Grizzlies', c1: '#5D76A9', c2: '#12173F' },
  MIA: { city: 'Miami', name: 'Heat', c1: '#98002E', c2: '#F9A01B' },
  MIL: { city: 'Milwaukee', name: 'Bucks', c1: '#00471B', c2: '#EEE1C6' },
  MIN: { city: 'Minnesota', name: 'Timberwolves', c1: '#0C2340', c2: '#78BE20' },
  NOP: { city: 'New Orleans', name: 'Pelicans', c1: '#0C2340', c2: '#C8102E' },
  NYK: { city: 'New York', name: 'Knicks', c1: '#006BB6', c2: '#F58426' },
  OKC: { city: 'Oklahoma City', name: 'Thunder', c1: '#007AC1', c2: '#EF3B24' },
  ORL: { city: 'Orlando', name: 'Magic', c1: '#0077C0', c2: '#C4CED4' },
  PHI: { city: 'Philadelphia', name: '76ers', c1: '#006BB6', c2: '#ED174C' },
  PHX: { city: 'Phoenix', name: 'Suns', c1: '#1D1160', c2: '#E56020' },
  POR: { city: 'Portland', name: 'Trail Blazers', c1: '#E03A3E', c2: '#111111' },
  SAC: { city: 'Sacramento', name: 'Kings', c1: '#5A2D81', c2: '#63727A' },
  SAS: { city: 'San Antonio', name: 'Spurs', c1: '#111111', c2: '#C4CED4' },
  TOR: { city: 'Toronto', name: 'Raptors', c1: '#CE1141', c2: '#111111' },
  UTA: { city: 'Utah', name: 'Jazz', c1: '#002B5C', c2: '#F9A01B' },
  WAS: { city: 'Washington', name: 'Wizards', c1: '#002B5C', c2: '#E31837' },
}

export const team = (abbr: string): TeamInfo =>
  TEAMS[abbr] ?? { city: abbr, name: '', c1: '#3b3a33', c2: '#9a9384' }
