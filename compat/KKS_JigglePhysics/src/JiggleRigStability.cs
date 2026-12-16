namespace KksJigglePhysics
{
    internal struct JiggleRigStability
    {
        private ulong _signature;
        private int _frame;

        public bool Observe(ulong signature, int frame)
        {
            if (signature == 0)
            {
                _signature = 0;
                return false;
            }
            if (_signature != signature)
            {
                _signature = signature;
                _frame = frame;
                return false;
            }
            return _frame != frame;
        }
    }
}
