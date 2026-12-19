// Движок симуляции жизни: человек (шаг = год) или муха (шаг = день).
class Life
{
    static readonly Random R = new();

    public bool Fly;
    public int Gen = 1, Age, Health = 100, Happy = 60, Edu, Job, Study, Energy = 50, Eggs, Offspring, Grandkids;
    public bool Alive = true, Married, House, Mate;
    public double Money;
    public List<int> Kids = new();
    public List<string> Log = new();
    int lastClutch = -9;
    public string Pending = "";   // событие от пользователя, о котором Akvin ещё не «узнала»

    // Событие, которое пользователь добавил по ходу жизни. delta: деньги (человек) или энергия (муха)
    public void Inject(string text, double delta)
    {
        if (Fly) Energy = Math.Clamp(Energy + (int)delta, 0, 100); else Money += delta;
        Pending += (Pending.Length > 0 ? "; " : "") + text;
        Note($"Событие от вас: {text}");
    }

    static readonly string[] Rom = { "", "", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };
    public string Name => Gen == 1 ? "Akvin" : Gen < Rom.Length ? "Akvin " + Rom[Gen] : "Akvin " + Gen;
    public int MaxAction => Fly ? 5 : 6;

    static string F(double v) => v.ToString("N0");
    static int Cl(int v) => Math.Clamp(v, 0, 100);
    void Note(string t) => Log.Add(Fly ? $"[день {Age}] {t}" : $"[{Age} лет] {t}");

    public int? Forced() => !Fly && Age < 17 ? 2 : null;

    public void Step(int action)
    {
        if (Fly) StepFly(action); else StepHuman(action);
    }

    // ---------------- Человек ----------------
    void StepHuman(int action)
    {
        Age++;
        bool child = Age < 18, retired = Age >= 65;
        if (child) action = 2;
        if (retired && action <= 3) action = 6;

        double cost = child ? 0 : 9000 + 4500 * Kids.Count(k => k < 18) + (Married ? 4000 : 0) - (House ? 3000 : 0);
        double income = 0;
        if (retired) income = 9000 + 1500 * Job;
        else if (Job > 0 && !child) income = (12000 + 7000 * Job + 4000 * Edu) * (action == 1 ? 1.25 : 0.55);

        if (action == 1)
        {
            if (Job == 0) { Job = 1; Note("нашёл(а) первую работу"); }
            else if (Job < 5 && R.NextDouble() < 0.16 + 0.04 * Edu) { Job++; Note($"повышение, уровень работы {Job}"); }
            Health -= 1; Happy -= 1;
        }
        else if (action == 2)
        {
            if (!child)
            {
                cost += 3000;
                Study++;
                int e = Math.Min(5, Study / 2);
                if (e > Edu) { Edu = e; Note($"образование выросло до уровня {Edu}"); }
            }
        }
        else if (action == 3)
        {
            double inv = Math.Max(5000, Math.Min(Money * 0.3, 100000));
            if (Money < inv) { Happy -= 2; }
            else
            {
                Money -= inv;
                if (R.NextDouble() < 0.35 + 0.05 * Edu)
                {
                    double gain = inv * (1.4 + R.NextDouble() * 2.2);
                    Money += gain; Happy += 5;
                    Note($"бизнес выстрелил, прибыль {F(gain - inv)}");
                }
                else { Happy -= 6; Note($"бизнес прогорел, потеряно {F(inv)}"); }
            }
        }
        else if (action == 4)
        {
            if (!Married && Age >= 20 && Age <= 50)
            {
                if (R.NextDouble() < 0.45) { Married = true; Happy += 10; Note("нашёл(а) любовь и создал(а) семью"); }
            }
            else if (Married && Age <= 45 && Kids.Count < 4 && R.NextDouble() < 0.45)
            {
                Kids.Add(0); Happy += 8; cost += 3000;
                Note($"родился ребёнок (детей: {Kids.Count})");
            }
            else Happy += 2;
        }
        else if (action == 5)
        {
            if (Money > 0) Money *= 1 + (R.NextDouble() * 0.14 - 0.02);
            if (!House && Money > 180000) { Money -= 150000; House = true; Happy += 8; Note("купил(а) дом"); }
        }
        else
        {
            Health += 6; Happy += 3; cost += 1000;
        }

        Money += income - cost;

        for (int i = 0; i < Kids.Count; i++)
        {
            Kids[i]++;
            if (Kids[i] >= 25 && Kids[i] <= 40 && R.NextDouble() < 0.07)
            {
                Grandkids++;
                if (Grandkids <= 6) Note($"родился внук или внучка (всего: {Grandkids})");
            }
        }

        if (R.NextDouble() < 0.22)
        {
            switch (R.Next(6))
            {
                case 0: Health -= 10 + R.Next(20); Money -= 3000 + R.Next(15000); Note("серьёзная болезнь"); break;
                case 1: if (R.NextDouble() < 0.12) { Money += 100000; Happy += 10; Note("выиграл(а) в лотерею 100 000"); } break;
                case 2: if (Job > 0 && !retired) { Job--; Happy -= 6; Note("потерял(а) работу"); } break;
                case 3: Money -= 2000 + R.Next(8000); Note("крупная неожиданная трата"); break;
                case 4: Happy += 5; Note("хороший год, много радости"); break;
                default: break;
            }
        }

        if (Age > 45) Health -= R.Next(0, 3) + (Age > 70 ? R.Next(0, 4) : 0);
        if (Money < 0) { Happy -= 4; Health -= 1; }
        Health = Cl(Health); Happy = Cl(Happy);

        double risk = Age < 40 ? 0.002 : Age < 60 ? 0.01 : Age < 80 ? 0.04 : 0.15;
        if (Health < 30) risk *= 2;
        if (Health <= 0 || Age >= 105 || R.NextDouble() < risk)
        {
            Alive = false;
            Note($"умер(ла) в {Age} лет");
        }
    }

    // ---------------- Муха ----------------
    void StepFly(int action)
    {
        Age++;
        Energy -= 12;
        bool hide = action == 5;

        if (action == 1)
        {
            Energy += 25 + R.Next(15);
            if (R.NextDouble() < 0.10) { Alive = false; Note("попала в паутину, пока искала еду"); }
        }
        else if (action == 2) Energy += 6;
        else if (action == 3)
        {
            if (!Mate && Age >= 3 && R.NextDouble() < 0.35 + Energy / 250.0) { Mate = true; Note("нашла пару"); }
        }
        else if (action == 4)
        {
            if (Mate && Energy > 35 && Age - lastClutch >= 3)
            {
                int eggs = 40 + R.Next(80);
                Eggs += eggs; lastClutch = Age; Energy -= 25;
                Note($"отложила {eggs} яиц");
            }
            else Energy -= 3;
        }
        else Energy -= 3;

        if (Alive && R.NextDouble() < (hide ? 0.01 : 0.06))
        {
            Alive = false;
            Note(R.Next(2) == 0 ? "убита мухобойкой" : "съедена хищником");
        }
        Energy = Math.Min(100, Energy);
        if (Alive && Energy <= 0) { Alive = false; Note("умерла от голода"); }
        if (Alive && Age > 20 && R.NextDouble() < (Age - 20) * 0.08) { Alive = false; Note("умерла от старости"); }

        if (!Alive)
        {
            Offspring = (int)Math.Round(Eggs * (0.04 + R.NextDouble() * 0.06));
            Note($"жизнь закончилась; выросло потомков: {Offspring}");
        }
    }

    // ---------------- Решения ----------------
    // Запасной «разум» без нейросети
    public int AutoChoice()
    {
        if (Fly)
        {
            if (Energy < 45) return 1;
            if (!Mate && Age >= 3) return 3;
            if (Mate && Energy > 45 && Age - lastClutch >= 3) return 4;
            return R.Next(3) == 0 ? 5 : 1;
        }
        if (Age < 17) return 2;
        if (Age < 24 && Edu < 3) return 2;
        if (Age >= 65) return R.Next(2) == 0 ? 6 : 5;
        if (Health < 40) return 6;
        if (!Married && Age < 42 && R.NextDouble() < 0.4) return 4;
        if (Married && Kids.Count < 3 && Age < 42 && R.NextDouble() < 0.45) return 4;
        if (Money > 60000 && R.NextDouble() < 0.35) return R.Next(2) == 0 ? 3 : 5;
        return 1;
    }

    // Описание ситуации для Akvin
    public string Prompt() => Fly
        ? $"Ты муха, день {Age}. Энергия: {Energy}/100. Пара: {(Mate ? "есть" : "нет")}. Отложено яиц: {Eggs}. Что делать ближайшие дни?\n1 - Искать еду (риск паутины)\n2 - Отдыхать\n3 - Искать пару\n4 - Откладывать яйца (нужна пара и энергия)\n5 - Прятаться (безопаснее)\nОтветь одной цифрой."
        : $"Тебе {Age} лет. Деньги: {F(Money)}. Здоровье: {Health}/100. Счастье: {Happy}/100. Образование: {Edu}/5. Работа: {(Job > 0 ? "есть" : "нет")}. Семья: {(Married ? "есть супруг(а)" : "один")}, детей: {Kids.Count}. Дом: {(House ? "есть" : "нет")}. Что делать ближайшие 5 лет?\n1 - Работать\n2 - Учиться\n3 - Начать бизнес (риск)\n4 - Создать семью и растить детей\n5 - Копить и инвестировать\n6 - Отдых и здоровье\nОтветь одной цифрой.";

    public string Stats() => Fly
        ? $"прожила дней: {Age}, яиц: {Eggs}, потомков: {Offspring}"
        : $"прожил(а) лет: {Age}, деньги: {F(Money)}, дом: {(House ? "да" : "нет")}, детей: {Kids.Count}, внуков: {Grandkids}, образование: {Edu}/5, счастье: {Happy}/100";

    public string StartText() => Fly ? $"запас энергии {Energy}/100" : $"{Age} лет, капитал {F(Money)}";

    // Следующее поколение: ребёнок (человек) или потомок (муха)
    public Life? NextGen()
    {
        if (Fly)
        {
            if (Offspring <= 0) return null;
            var f = new Life { Fly = true, Gen = Gen + 1, Energy = Math.Clamp(40 + Offspring * 2, 40, 100) };
            f.Note("новое поколение начинает жизнь");
            return f;
        }
        if (Kids.Count == 0) return null;
        double inh = Math.Max(0, Money) * 0.85 / Kids.Count + (House ? 150000 * 0.9 / Kids.Count : 0);
        var c = new Life { Gen = Gen + 1, Age = 18, Money = inh, Edu = Money > 100000 ? 2 : 1 };
        c.Study = c.Edu * 2;
        c.Note($"наследник начинает самостоятельную жизнь, наследство {F(inh)}");
        return c;
    }
}
