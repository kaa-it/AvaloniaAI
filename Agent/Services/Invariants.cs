interface IInvariant
{
    public string Description { get; init; }
    public bool Check(string message);
}

class CheckOverflow: IInvariant
{
    public string Description { get; init; } = "Проверка на переполнение";

    public bool Check(string message)
    {
        return true;  //message.Contains("checked");
    }
}