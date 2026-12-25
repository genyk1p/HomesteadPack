using System;
using System.Collections.Generic;

namespace Homestead.Acceptance.Core
{
    /// <summary>One tank of a part as it was before the measurement.</summary>
    public sealed class TankRecord
    {
        public uint Part;
        public double Level, Room;
        /// <summary>The tank was closed by the player: nothing flows out of it or into it, the measurement leaves it alone.</summary>
        public bool Closed;
    }

    /// <summary>
    /// ПМ7–ПМ9: one resource of a ship under measurement — its true levels before it, what the crew took of them since, and what
    /// the station's processes gave and took.
    ///
    /// A resource of the model (<see cref="Swapped"/>) has its tanks put at a low level, the same for every ship; the player's
    /// own amount stays here. After every step the crew's part goes back into the tank out of that amount, and what the processes
    /// took below the level is poured in from the node's stream — the sum of it is the station's input. What rises over the level
    /// is its output. Any other resource is only watched: it must not fall (it is not the node's), and what it gained is taken
    /// back at the end. ElectricCharge is put at the level too, but nothing is poured in and nothing returned: it must hold itself.
    ///
    /// The way back (<see cref="Target"/>) is a level, not a difference: written twice it is the same.
    /// Amounts are sums over the open tanks, units of the game.
    /// </summary>
    public sealed class ResourceLedger
    {
        const double Tiny = 1e-9;

        public string Name;
        public bool Swapped, Energy;
        /// <summary>The reactors burn it from the common tanks (ПМ8 в): watched, and may fall.</summary>
        public bool Fuel;
        public readonly List<TankRecord> Tanks = new List<TankRecord>();

        /// <summary>The true amount and the room of the open tanks at the start.</summary>
        public double Start { get; private set; }
        public double Room { get; private set; }
        /// <summary>What the crew and its life support moved since the start (signed).</summary>
        public double Crew { get; private set; }
        /// <summary>What the processes took in the step that failed and the mod did not pour in: the player's loss (ПМ9, ПМ16).</summary>
        public double Lost { get; private set; }
        /// <summary>The amount in the tanks after the last step.</summary>
        public double Last { get; private set; }
        double floor;
        /// <summary>The tanks' level is never put under so much: the crew drinks at once what it needs for hours, and a low tank
        /// would give it less.</summary>
        public double Least;

        // since the phase began
        double phaseStart;
        /// <summary>Poured in from the node; moved by the station's processes (signed).</summary>
        public double Poured { get; private set; }
        public double Station { get; private set; }
        /// <summary>Dug out of the body by the ship's drills since the phase began: all of it, with what its processes drank (ПМ11).</summary>
        public double Mined { get; private set; }

        public void Dig(double units) => Mined += Math.Max(0, units);

        /// <summary>The tanks are recorded: the sums, and the measurement's first amount.</summary>
        public void Begin()
        {
            Start = Room = 0;
            foreach (var t in Tanks)
            {
                if (t.Closed) continue;
                Start += t.Level;
                Room += t.Room;
            }
            Last = Start;
            Crew = Lost = 0;
            NewPhase();
        }

        /// <summary>ПМ7: the tanks are put at <paramref name="share"/> of their room (<see cref="Least"/>); the amount to write. The counts
        /// start anew.</summary>
        public double Level(double share)
        {
            floor = Math.Min(Room, Math.Max(share * Room, Least));
            Last = floor;
            NewPhase();
            return Last;
        }

        public void NewPhase()
        {
            phaseStart = Last;
            Poured = Station = Mined = 0;
        }

        /// <summary>
        /// A step: the tanks hold <paramref name="now"/>, of the change the crew made <paramref name="crew"/> (signed, as
        /// Kerbalism's brokers asked for it). <paramref name="pour"/> — the step is good: the station's inputs are poured in; else
        /// they are the player's loss. <paramref name="fades"/> — what went out of the tanks by itself (an Interstellar battery's own discharge): not the
        /// station's work, it does not live by it. Returns the amount the tanks must hold now.
        /// </summary>
        public double Step(double now, double crew, bool pour, double fades = 0)
        {
            double change = now - Last;
            if (Energy)
            {
                Last = now;
                return now;
            }
            double station = change - crew + fades;
            // a broker says what was asked, not what went through a full or an empty tank (ПМ-Ф1): the part that did not is not
            // the station's
            if (crew > 0 && station < 0 && now >= Room * (1 - Tiny))
            {
                crew = Math.Max(0, crew + station);
                station = change - crew;
            }
            else if (crew < 0 && station > 0 && now <= Tiny * Math.Max(1, Room))
            {
                crew = Math.Min(0, crew + station);
                station = change - crew;
            }
            Crew += crew;
            Station += station;
            if (!Swapped)
            {
                Last = now;
                return now;
            }
            double level = Math.Max(0, Math.Min(Room, Last + station));
            if (!pour)
                Lost += Math.Max(0, Last - level);
            else if (level < floor)
            {
                Poured += floor - level;
                level = floor;
            }
            Last = level;
            return level;
        }

        /// <summary>ПМ8 е: the crew drew more than the player had (its supplies are the player's own, hidden while the tank is at
        /// the level).</summary>
        public bool CrewOut => Swapped && !Energy && Start + Crew < -Tiny * Math.Max(1, Room);

        /// <summary>ПМ11: the station lives by what it had aboard (a resource the node does not give fell since the phase began).</summary>
        public bool LivesByReserve => !Swapped && !Fuel && Station < -AcceptNumbers.ReserveTol * Room;

        /// <summary>…and it is gone.</summary>
        public bool RanOut(double now) => LivesByReserve && now <= Tiny * Math.Max(1, Room);

        /// <summary>ПМ11: what the phase brought net — over zero the station gives, under zero it takes. What was poured in and
        /// came back later (a day's light, a process that stops and goes) cancels out.</summary>
        public double Net => Energy ? 0 : Swapped ? Last - phaseStart - Poured : Fuel ? Math.Max(0, Station) : Station;

        /// <summary>The tanks are full of what the station gives: the rest of its output is not counted (ПМ11) — all of it, when they were
        /// full before the counted day.</summary>
        public bool Topped => Swapped && !Energy && Last >= Room * (1 - 1e-6) && Last > floor * (1 + 1e-9);

        /// <summary>The room over the level when the phase began: the most that can be counted as output.</summary>
        public double RoomAtPhase => Room - phaseStart;

        public double PhaseStart => phaseStart;

        /// <summary>
        /// ПМ9: what the open tanks must hold after the measurement, given what they hold (<paramref name="now"/>): a swapped one —
        /// the true amount less the crew's part, less what the processes took and nobody poured in (the failed step, and what
        /// left since the last step); a watched one — as it is, but no more than the true amount with the crew's part (what it
        /// gained goes). NaN — leave it as it is.
        /// </summary>
        public double Target(double now)
        {
            if (Energy) return Start;
            if (Swapped) return Math.Max(0, Math.Min(Room, Start + Crew - Lost - Math.Max(0, Last - now)));
            double most = Math.Max(0, Start + Crew);
            return now > most + Tiny * Math.Max(1, Room) ? most : double.NaN;
        }

        /// <summary>
        /// The share of every tank of an amount <paramref name="total"/> of the open tanks, after their true levels: less than there
        /// was — each keeps the same share of its own, more — the rest by the free room. A closed tank keeps its level.
        /// </summary>
        public static double[] Spread(IList<TankRecord> tanks, double total)
        {
            double sum = 0, room = 0;
            foreach (var t in tanks)
                if (!t.Closed)
                {
                    sum += t.Level;
                    room += t.Room;
                }
            total = Math.Max(0, Math.Min(room, total));
            var levels = new double[tanks.Count];
            double free = room - sum;
            for (int i = 0; i < tanks.Count; i++)
            {
                var t = tanks[i];
                levels[i] = t.Closed ? t.Level
                    : total <= sum ? (sum > 0 ? t.Level * (total / sum) : 0)
                    : t.Level + (free > 0 ? (total - sum) * ((t.Room - t.Level) / free) : 0);
            }
            return levels;
        }

        /// <summary>New levels of tanks that hold <paramref name="levels"/> (rooms <paramref name="rooms"/>) when their sum becomes
        /// <paramref name="total"/>: what is added goes by the free room, what is taken by the amount.</summary>
        public static void Move(double[] levels, double[] rooms, double total)
        {
            double sum = 0, room = 0;
            for (int i = 0; i < levels.Length; i++)
            {
                sum += levels[i];
                room += rooms[i];
            }
            total = Math.Max(0, Math.Min(room, total));
            double free = room - sum;
            for (int i = 0; i < levels.Length; i++)
                levels[i] = total <= sum ? (sum > 0 ? levels[i] * (total / sum) : 0)
                    : levels[i] + (free > 0 ? (total - sum) * ((rooms[i] - levels[i]) / free) : 0);
        }
    }
}
